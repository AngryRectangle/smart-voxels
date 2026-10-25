using System.Text.Json.Nodes;

namespace SmartVoxels.Server.Tests;

public class ServerTests
{
    private static JsonObject MakeGrid(TestClient client, JsonObject? settings = null, int worlds = 2, long maxTicks = 0)
    {
        var (header, _) = client.Call(new JsonObject
        {
            ["op"] = "make",
            ["scenario"] = "grid",
            ["settings"] = settings ?? [],
            ["worlds"] = worlds,
            ["seed"] = 5,
            ["control"] = new JsonArray("bot"),
            ["observe"] = new JsonArray("drone"),
            ["max_ticks"] = maxTicks,
        });
        return header["spec"]!.AsObject();
    }

    private static List<WorldBlock> Reset(TestClient client, JsonObject spec)
    {
        var (header, body) = client.Call(new JsonObject { ["op"] = "reset", ["env"] = spec["env"]!.GetValue<int>() });
        return TestClient.Decode(spec, header, body);
    }

    private static List<WorldBlock> Step(TestClient client, JsonObject spec, params ActionRequest[][] perWorld)
    {
        var (header, body) = client.Call(new JsonObject { ["op"] = "step", ["env"] = spec["env"]!.GetValue<int>() }, TestClient.EncodeActions(perWorld));
        return TestClient.Decode(spec, header, body);
    }

    private static ActionRequest[] Repeat(ActionRequest action, int count) => Enumerable.Repeat(action, count).ToArray();

    [Fact]
    public void Hello_lists_scenarios_and_their_settings()
    {
        using var client = new TestClient(new GridScenario(), new RogueScenario());

        var (hello, _) = client.Call(new JsonObject { ["op"] = "hello", ["protocol"] = 1 });
        Assert.Equal(1, hello["protocol"]!.GetValue<int>());
        Assert.Equal(["grid", "rogue"], hello["scenarios"]!.AsArray().Select(n => n!.GetValue<string>()));

        var (list, _) = client.Call(new JsonObject { ["op"] = "scenarios" });
        var settings = list["scenarios"]![0]!["settings"]!.AsArray().ToDictionary(s => s!["name"]!.GetValue<string>());
        Assert.Equal(["width", "bots", "floor", "weights", "seed_dependent_layout"], settings.Keys);
        Assert.Equal("int", settings["width"]!["type"]!.GetValue<string>());
        Assert.Equal(8, settings["width"]!["default"]!.GetValue<int>());
        Assert.Equal("Edge length of the square floor.", settings["width"]!["description"]!.GetValue<string>());
        Assert.Equal(["stone", "bare_ground"], settings["floor"]!["choices"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Equal("stone", settings["floor"]!["default"]!.GetValue<string>());
        Assert.Equal("list[float]", settings["weights"]!["type"]!.GetValue<string>());
        Assert.Equal("bool", settings["seed_dependent_layout"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void Make_describes_everything_a_policy_needs()
    {
        using var client = new TestClient(new GridScenario());

        var spec = MakeGrid(client, new JsonObject { ["width"] = 6, ["floor"] = "bare_ground" });

        Assert.Equal(6, spec["settings"]!["width"]!.GetValue<int>());
        Assert.Equal(3, spec["settings"]!["bots"]!.GetValue<int>());
        Assert.Equal("bare_ground", spec["settings"]!["floor"]!.GetValue<string>());
        Assert.Equal([6, 6, 3], spec["size"]!.AsArray().Select(n => n!.GetValue<int>()));
        Assert.Equal(["air", "stone"], spec["materials"]!.AsArray().Select(m => m!["name"]!.GetValue<string>()));
        Assert.Equal(["moves", "seed_parity"], spec["globals"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Equal("lost_conflict", spec["results"]!.AsArray()[(int)ActionResult.LostConflict]!.GetValue<string>());

        var bot = spec["entity_types"]![0]!;
        Assert.Equal("bot", bot["name"]!.GetValue<string>());
        Assert.True(bot["controlled"]!.GetValue<bool>());
        Assert.Equal("reward", bot["reward_column"]!.GetValue<string>());
        Assert.Equal(9, bot["observation_size"]!.GetValue<int>());
        var origin = bot["sensors"]![1]!;
        Assert.Equal("origin", origin["name"]!.GetValue<string>());
        Assert.Equal("beacon", origin["kind"]!.GetValue<string>());
        Assert.Equal(6, origin["offset"]!.GetValue<int>());
        Assert.Equal([3], origin["shape"]!.AsArray().Select(n => n!.GetValue<int>()));
        Assert.Equal("one_hot", bot["sensors"]![0]!["properties"]!["encoding"]!.GetValue<string>());
        var turn = bot["actuators"]![1]!;
        Assert.Equal(2, turn["code"]!.GetValue<int>());
        Assert.Equal(Directions.Names, turn["argument_names"]!.AsArray().Select(n => n!.GetValue<string>()));

        var drone = spec["entity_types"]![1]!;
        Assert.False(drone["controlled"]!.GetValue<bool>());
        Assert.True(drone["reported"]!.GetValue<bool>());
    }

    [Fact]
    public void Bad_requests_explain_themselves_and_keep_the_connection()
    {
        using var client = new TestClient(new GridScenario(), new RogueScenario());
        JsonObject Make(string scenario, JsonObject settings, string control = "bot") => new()
        {
            ["op"] = "make",
            ["scenario"] = scenario,
            ["settings"] = settings,
            ["control"] = new JsonArray(control),
        };

        Assert.Contains("no setting 'speed'", client.Fail(Make("grid", new JsonObject { ["speed"] = 2 })));
        Assert.Contains("width, bots", client.Fail(Make("grid", new JsonObject { ["speed"] = 2 })));
        Assert.Contains("Setting 'width' of scenario 'grid' must be int, got \"big\"", client.Fail(Make("grid", new JsonObject { ["width"] = "big" })));
        Assert.Contains("Unknown scenario 'maze'", client.Fail(Make("maze", [])));
        Assert.Contains("Cannot control 'ant'", client.Fail(Make("grid", [], control: "ant")));
        Assert.Contains("must create its world with ScenarioContext.CreateWorld", client.Fail(Make("rogue", [], control: "bot")));
        Assert.Contains("different layout", client.Fail(new JsonObject
        {
            ["op"] = "make",
            ["scenario"] = "grid",
            ["settings"] = new JsonObject { ["seed_dependent_layout"] = true },
            ["worlds"] = 2,
        }));
        Assert.Contains("Unknown op", client.Fail(new JsonObject { ["op"] = "dance" }));

        client.Call(new JsonObject { ["op"] = "hello" });
    }

    [Fact]
    public void Steps_apply_actions_and_report_rewards_results_and_observations()
    {
        using var client = new TestClient(new GridScenario());
        var spec = MakeGrid(client);
        var move = new ActionRequest(1, (byte)Direction.PosX);

        var start = Reset(client, spec);
        Assert.Equal([5UL, 6UL], start.Select(w => w.Seed));
        Assert.All(start, w => Assert.Equal(0, w.Tick));
        Assert.Equal(3, start[0].Agents["bot"].Ids.Length);
        Assert.Equal(new[] { -1f, -1f, -1f }, start[0].Agents["bot"].Observations[6..9]);

        var after = Step(client, spec, Repeat(move, 3), []);

        var moved = after[0].Agents["bot"];
        Assert.Equal(start[0].Agents["bot"].Ids, moved.Ids);
        Assert.Equal([1f, 1f, 1f], moved.Rewards);
        Assert.All(moved.Results, r => Assert.Equal((byte)ActionResult.Success, r));
        Assert.Equal([1, 0, 1, 0, 1, 0], moved.Actions);
        Assert.Equal(new[] { 1f, 0f, 0f, 0f, 0f, 0f, -2f, -1f, -1f }, moved.Observations[..9]);
        Assert.Equal(3.0, after[0].Globals[0]);

        var idle = after[1].Agents["bot"];
        Assert.Equal([0f, 0f, 0f], idle.Rewards);
        Assert.All(idle.Results, r => Assert.Equal((byte)ActionResult.None, r));

        var drone = after[1].Agents["drone"];
        Assert.Single(drone.Ids);
        Assert.Equal([1, 0], drone.Actions);
        Assert.Equal(1L, after[1].Tick);
    }

    [Fact]
    public void Entities_that_leave_report_their_last_reward_and_extinction_ends_the_episode()
    {
        using var client = new TestClient(new GridScenario());
        var spec = MakeGrid(client, new JsonObject { ["width"] = 4 }, worlds: 1);
        var move = new ActionRequest(1, (byte)Direction.PosX);
        var ids = Reset(client, spec)[0].Agents["bot"].Ids;

        var first = Step(client, spec, Repeat(move, 3))[0];
        Assert.Empty(first.Agents["bot"].DepartedIds);
        Assert.False(first.Terminated);

        var second = Step(client, spec, Repeat(move, 3))[0];
        Assert.Equal(ids, second.Agents["bot"].DepartedIds);
        Assert.Equal([-4f, -4f, -4f], second.Agents["bot"].DepartedRewards);
        Assert.Empty(second.Agents["bot"].Ids);
        Assert.True(second.Terminated);
    }

    [Fact]
    public void Episodes_are_truncated_at_max_ticks_and_reset_starts_new_ones()
    {
        using var client = new TestClient(new GridScenario());
        var spec = MakeGrid(client, maxTicks: 2);
        Reset(client, spec);

        Assert.False(Step(client, spec, [], [])[0].Truncated);
        var end = Step(client, spec, [], []);
        Assert.All(end, w => Assert.True(w.Truncated));

        var (header, body) = client.Call(new JsonObject
        {
            ["op"] = "reset",
            ["env"] = spec["env"]!.GetValue<int>(),
            ["worlds"] = new JsonArray(1),
            ["seeds"] = new JsonArray(42),
        });
        var restarted = Assert.Single(TestClient.Decode(spec, header, body));
        Assert.Equal((42UL, 1, 0L), (restarted.Seed, restarted.Episode, restarted.Tick));

        // World 0 was stepped, so it starts episode 1; world 1 has not moved since its reset and is kept.
        var all = Reset(client, spec);
        Assert.Equal((1, 0L), (all[0].Episode, all[0].Tick));
        Assert.NotEqual(5UL, all[0].Seed);
        Assert.Equal(42UL, all[1].Seed);
    }

    [Fact]
    public void A_rejected_step_changes_nothing()
    {
        using var client = new TestClient(new GridScenario());
        var spec = MakeGrid(client);
        Reset(client, spec);
        var move = new ActionRequest(1, (byte)Direction.PosX);

        var error = client.Fail(new JsonObject { ["op"] = "step", ["env"] = spec["env"]!.GetValue<int>() }, TestClient.EncodeActions(Repeat(move, 3), Repeat(move, 2)));
        Assert.Contains("World 1: got 2 actions for 3 'bot' entities", error);

        var after = Step(client, spec, [], Repeat(move, 3));
        Assert.All(after, w => Assert.Equal(1L, w.Tick));
        Assert.Equal([0f, 0f, 0f], after[0].Agents["bot"].Rewards);
        Assert.Equal([1f, 1f, 1f], after[1].Agents["bot"].Rewards);
    }

    [Fact]
    public void Same_seed_and_actions_give_identical_responses()
    {
        static byte[] Run()
        {
            using var client = new TestClient(new GridScenario());
            var spec = MakeGrid(client, new JsonObject { ["width"] = 16 });
            client.Call(new JsonObject { ["op"] = "reset", ["env"] = 1 });
            var rng = new Rng(9);
            byte[] last = [];
            for (int t = 0; t < 20; t++)
            {
                var actions = Enumerable.Range(0, 2)
                    .Select(_ => Enumerable.Range(0, 3).Select(_ => new ActionRequest((byte)rng.NextInt(3), (byte)rng.NextInt(6))).ToArray())
                    .ToArray();
                last = client.Call(new JsonObject { ["op"] = "step", ["env"] = 1 }, TestClient.EncodeActions(actions)).Body;
            }

            return last;
        }

        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void World_zero_can_be_recorded()
    {
        string path = Path.Combine(Path.GetTempPath(), $"smartvoxels-test-{Guid.NewGuid():N}-{{episode}}.svrec");
        using (var client = new TestClient(new GridScenario()))
        {
            var (header, _) = client.Call(new JsonObject
            {
                ["op"] = "make",
                ["scenario"] = "grid",
                ["control"] = new JsonArray("bot"),
                ["record"] = path,
            });
            var spec = header["spec"]!.AsObject();
            Reset(client, spec);
            Step(client, spec, Array.Empty<ActionRequest>());
            client.Call(new JsonObject { ["op"] = "close", ["env"] = 1 });
        }

        string file = path.Replace("{episode}", "0");
        Assert.True(new FileInfo(file).Length > 0);
        File.Delete(file);
    }
}
