using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace SmartVoxels.Server.Tests;

/// <summary>Talks to a real server over loopback TCP, decoding responses the way the Python client does.</summary>
internal sealed class TestClient : IDisposable
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly Task _server;

    public TestClient(params IScenario[] scenarios)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _server = Task.Run(() =>
        {
            using var connection = listener.AcceptTcpClient();
            listener.Stop();
            using var stream = connection.GetStream();
            ScenarioServer.Serve(stream, scenarios);
        });
        _client = new TcpClient();
        _client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        _stream = _client.GetStream();
    }

    public (JsonObject Header, byte[] Body) Send(JsonObject request, byte[]? body = null)
    {
        Wire.Write(_stream, request, body ?? []);
        Assert.True(Wire.TryRead(_stream, out var header, out var responseBody), "The server closed the connection.");
        return (header, responseBody);
    }

    /// <summary>Sends a request that must succeed.</summary>
    public (JsonObject Header, byte[] Body) Call(JsonObject request, byte[]? body = null)
    {
        var (header, responseBody) = Send(request, body);
        Assert.True(header["ok"]!.GetValue<bool>(), header["error"]?.GetValue<string>());
        return (header, responseBody);
    }

    /// <summary>Sends a request that must fail, and returns its error message.</summary>
    public string Fail(JsonObject request, byte[]? body = null)
    {
        var (header, _) = Send(request, body);
        Assert.False(header["ok"]!.GetValue<bool>());
        return header["error"]!.GetValue<string>();
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Decodes the per-world blocks of a reset or step response.</summary>
    public static List<WorldBlock> Decode(JsonObject spec, JsonObject header, byte[] body)
    {
        var reported = spec["entity_types"]!.AsArray().Where(t => t!["reported"]!.GetValue<bool>()).ToList();
        int globals = spec["globals"]!.AsArray().Count;
        var worlds = new List<WorldBlock>();
        int offset = 0;
        foreach (var world in header["worlds"]!.AsArray())
        {
            offset = Align(offset, 8);
            var globalValues = Take<double>(body, ref offset, globals);
            var agents = new Dictionary<string, AgentBlock>();
            var counts = world!["agents"]!.AsArray();
            for (int t = 0; t < reported.Count; t++)
            {
                int n = counts[t]![0]!.GetValue<int>();
                int k = counts[t]![1]!.GetValue<int>();
                int size = reported[t]!["observation_size"]!.GetValue<int>();
                var ids = Take<uint>(body, ref offset, n);
                var observations = Take<float>(body, ref offset, n * size);
                var rewards = Take<float>(body, ref offset, n);
                var results = Take<byte>(body, ref offset, n);
                var actions = Take<byte>(body, ref offset, 2 * n);
                offset = Align(offset, 4);
                var departedIds = Take<uint>(body, ref offset, k);
                var departedRewards = Take<float>(body, ref offset, k);
                agents[reported[t]!["name"]!.GetValue<string>()] =
                    new AgentBlock(ids, observations, rewards, results, actions, departedIds, departedRewards);
            }

            worlds.Add(new WorldBlock(
                world["tick"]!.GetValue<long>(),
                world["episode"]!.GetValue<int>(),
                world["seed"]!.GetValue<ulong>(),
                world["terminated"]!.GetValue<bool>(),
                world["truncated"]!.GetValue<bool>(),
                globalValues,
                agents));
        }

        Assert.Equal(body.Length, offset);
        return worlds;
    }

    /// <summary>Encodes a step request: per world, per controlled type, the actions (or none).</summary>
    public static byte[] EncodeActions(params ActionRequest[][] perWorld)
    {
        var bytes = new List<byte>();
        foreach (var actions in perWorld)
        {
            bytes.AddRange(BitConverter.GetBytes((uint)actions.Length));
            bytes.AddRange(MemoryMarshal.AsBytes(actions.AsSpan()).ToArray());
            while (bytes.Count % 4 != 0)
            {
                bytes.Add(0);
            }
        }

        return [.. bytes];
    }

    private static T[] Take<T>(byte[] body, ref int offset, int count)
        where T : unmanaged
    {
        var values = MemoryMarshal.Cast<byte, T>(body.AsSpan(offset, count * System.Runtime.CompilerServices.Unsafe.SizeOf<T>())).ToArray();
        offset += count * System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        return values;
    }

    private static int Align(int offset, int alignment) => (offset + alignment - 1) / alignment * alignment;
}

internal sealed record AgentBlock(
    uint[] Ids,
    float[] Observations,
    float[] Rewards,
    byte[] Results,
    byte[] Actions,
    uint[] DepartedIds,
    float[] DepartedRewards);

internal sealed record WorldBlock(
    long Tick,
    int Episode,
    ulong Seed,
    bool Terminated,
    bool Truncated,
    double[] Globals,
    Dictionary<string, AgentBlock> Agents);
