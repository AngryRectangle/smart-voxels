using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SmartVoxels.Server;

/// <summary>
/// Serves scenarios to an external client (the Python package) over a local TCP connection, one request and one
/// response at a time. Requests (header "op"):
/// <list type="bullet">
/// <item>hello: protocol version and scenario names.</item>
/// <item>scenarios: each scenario's description and settings schema.</item>
/// <item>make: builds an environment of N worlds from a scenario and settings; returns its spec.</item>
/// <item>reset / step: start episodes / step all worlds; bulk data in the body (see <see cref="EnvSession"/>).</item>
/// <item>close: disposes an environment. shutdown: ends the session.</item>
/// </list>
/// Every response has "ok"; failed requests carry "error" and leave the connection usable.
/// </summary>
public static class ScenarioServer
{
    public const int ProtocolVersion = 1;

    /// <summary>Printed on stdout, followed by the port, once the server accepts connections.</summary>
    public const string ReadyMarker = "SMARTVOXELS_READY";

    /// <summary>
    /// Command-line entry point: <c>[--port 0] [--host 127.0.0.1]</c>. Port 0 picks a free port; the chosen one is
    /// printed after <see cref="ReadyMarker"/>. Serves a single client and returns when it disconnects.
    /// </summary>
    public static int Run(string[] args, params IScenario[] scenarios)
    {
        int port = 0;
        var host = IPAddress.Loopback;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--port" when i + 1 < args.Length && int.TryParse(args[i + 1], out port):
                    i++;
                    break;
                case "--host" when i + 1 < args.Length && IPAddress.TryParse(args[i + 1], out var address):
                    host = address;
                    i++;
                    break;
                default:
                    Console.Error.WriteLine("usage: serve [--port 0] [--host 127.0.0.1]");
                    return 1;
            }
        }

        var listener = new TcpListener(host, port);
        listener.Start(backlog: 1);
        Console.WriteLine($"{ReadyMarker} {((IPEndPoint)listener.LocalEndpoint).Port}");
        Console.Out.Flush();

        using var client = listener.AcceptTcpClient();
        listener.Stop();
        client.NoDelay = true;
        client.SendBufferSize = 1 << 22;
        client.ReceiveBufferSize = 1 << 22;
        using var stream = new BufferedStream(client.GetStream(), 1 << 16);
        try
        {
            Serve(stream, scenarios);
        }
        catch (IOException)
        {
            // The client went away without saying goodbye (e.g. the Python process was killed).
        }

        return 0;
    }

    /// <summary>Answers requests on <paramref name="stream"/> until it closes or the client sends shutdown.</summary>
    public static void Serve(Stream stream, IReadOnlyList<IScenario> scenarios)
    {
        if (!BitConverter.IsLittleEndian)
        {
            throw new PlatformNotSupportedException("The wire format assumes a little-endian machine.");
        }

        using var session = new ServerSession(scenarios);
        var payload = new PayloadWriter();
        while (Wire.TryRead(stream, out var request, out var body))
        {
            payload.Clear();
            JsonObject response;
            try
            {
                response = session.Handle(request, body, payload);
                response["ok"] = true;
            }
            catch (Exception e)
            {
                payload.Clear();
                var cause = e is AggregateException { InnerExceptions.Count: 1 } aggregate ? aggregate.InnerExceptions[0] : e;
                response = new JsonObject { ["ok"] = false, ["error"] = cause.Message, ["kind"] = cause.GetType().Name };
            }

            Wire.Write(stream, response, payload.Written);
            if (session.ShutdownRequested)
            {
                return;
            }
        }
    }
}

/// <summary>State of one client connection: the scenarios offered and the environments it made.</summary>
internal sealed class ServerSession(IReadOnlyList<IScenario> scenarios) : IDisposable
{
    private readonly Dictionary<string, IScenario> _scenarios = CheckNames(scenarios);
    private readonly Dictionary<int, EnvSession> _envs = [];
    private int _nextEnv = 1;

    public bool ShutdownRequested { get; private set; }

    public JsonObject Handle(JsonObject request, byte[] body, PayloadWriter payload)
    {
        string op = request["op"]?.GetValue<string>() ?? throw new ArgumentException("The request has no 'op'.");
        return op switch
        {
            "hello" => Hello(request),
            "scenarios" => new JsonObject { ["scenarios"] = new JsonArray([.. _scenarios.Values.Select(DescribeScenario)]) },
            "make" => Make(request),
            "reset" => Env(request).Reset(Ints(request["worlds"]), ULongs(request["seeds"]), payload),
            "step" => Env(request).Step(body, payload),
            "close" => Close(request),
            "shutdown" => Shutdown(),
            _ => throw new ArgumentException($"Unknown op '{op}'."),
        };
    }

    public void Dispose()
    {
        foreach (var env in _envs.Values)
        {
            env.Dispose();
        }

        _envs.Clear();
    }

    private static Dictionary<string, IScenario> CheckNames(IReadOnlyList<IScenario> scenarios)
    {
        var byName = new Dictionary<string, IScenario>();
        foreach (var scenario in scenarios)
        {
            if (!byName.TryAdd(scenario.Name, scenario))
            {
                throw new ArgumentException($"Two scenarios are named '{scenario.Name}'.", nameof(scenarios));
            }
        }

        return byName;
    }

    private JsonObject Hello(JsonObject request)
    {
        int clientVersion = request["protocol"]?.GetValue<int>() ?? ScenarioServer.ProtocolVersion;
        if (clientVersion != ScenarioServer.ProtocolVersion)
        {
            throw new NotSupportedException($"The client speaks protocol {clientVersion}; this server speaks {ScenarioServer.ProtocolVersion}.");
        }

        return new JsonObject
        {
            ["server"] = "smartvoxels",
            ["protocol"] = ScenarioServer.ProtocolVersion,
            ["scenarios"] = new JsonArray([.. _scenarios.Keys.Select(name => (JsonNode)name)]),
        };
    }

    private static JsonObject DescribeScenario(IScenario scenario) => new()
    {
        ["name"] = scenario.Name,
        ["description"] = scenario.Description,
        ["settings"] = JsonSerializer.SerializeToNode(ScenarioSettings.Describe(scenario.SettingsType), ScenarioSettings.JsonOptions),
    };

    private JsonObject Make(JsonObject request)
    {
        string name = request["scenario"]?.GetValue<string>() ?? throw new ArgumentException("make needs a 'scenario'.");
        if (!_scenarios.TryGetValue(name, out var scenario))
        {
            throw new ArgumentException($"Unknown scenario '{name}'. Scenarios: {string.Join(", ", _scenarios.Keys)}.");
        }

        var settings = ScenarioSettings.Bind(scenario.SettingsType, request["settings"] as JsonObject, name);
        int worlds = request["worlds"]?.GetValue<int>() ?? 1;
        var options = new EnvOptions(
            Worlds: worlds,
            Seed: request["seed"]?.GetValue<ulong>() ?? 0,
            Control: Strings(request["control"]),
            Observe: Strings(request["observe"]),
            MaxTicks: request["max_ticks"]?.GetValue<long>() ?? 0,
            Threads: request["threads"]?.GetValue<int>() ?? Math.Min(worlds, Environment.ProcessorCount),
            RecordPath: request["record"]?.GetValue<string>());

        int id = _nextEnv++;
        var env = new EnvSession(id, scenario, settings, options);
        _envs[id] = env;
        return new JsonObject { ["spec"] = env.Spec };
    }

    private EnvSession Env(JsonObject request)
    {
        int id = request["env"]?.GetValue<int>() ?? throw new ArgumentException("The request has no 'env'.");
        return _envs.TryGetValue(id, out var env) ? env : throw new ArgumentException($"There is no environment {id}.");
    }

    private JsonObject Close(JsonObject request)
    {
        var env = Env(request);
        env.Dispose();
        _envs.Remove(request["env"]!.GetValue<int>());
        return [];
    }

    private JsonObject Shutdown()
    {
        ShutdownRequested = true;
        return [];
    }

    private static HashSet<string> Strings(JsonNode? node) =>
        node is JsonArray array ? [.. array.Select(n => n!.GetValue<string>())] : [];

    private static int[]? Ints(JsonNode? node) => node is JsonArray array ? [.. array.Select(n => n!.GetValue<int>())] : null;

    private static ulong[]? ULongs(JsonNode? node) => node is JsonArray array ? [.. array.Select(n => n!.GetValue<ulong>())] : null;
}
