using System.Text.Json;
using System.Text.Json.Nodes;

namespace SmartVoxels.Server;

/// <summary>
/// Everything an external policy needs to know about a world's layout: materials, globals, and per entity type
/// its columns, observation layout (sensors with offsets, shapes and properties) and actions. Contains nothing
/// that depends on the world's contents, so all worlds built from the same settings describe the same.
/// </summary>
public static class WorldDescription
{
    public static JsonObject Describe(World world, IReadOnlySet<string> controlled, IReadOnlySet<string> reported)
    {
        var spec = world.Spec;
        return new JsonObject
        {
            ["size"] = Ints(world.Size.X, world.Size.Y, world.Size.Z),
            ["up"] = "z",
            ["materials"] = Nodes(world.Materials.All.Select(m => new JsonObject
            {
                ["id"] = m.Id.Value,
                ["name"] = m.Name,
                ["solid"] = m.IsSolid,
                ["color"] = Hex(m.Color),
            })),
            ["globals"] = Strings(world.Globals.Names),
            ["directions"] = Strings(Directions.Names),
            ["direction_offsets"] = Nodes(Directions.AllOffsets.ToArray().Select(o => Ints(o.X, o.Y, o.Z))),
            ["results"] = Strings(Enum.GetNames<ActionResult>().Select(JsonNamingPolicy.SnakeCaseLower.ConvertName)),
            ["entity_types"] = Nodes(spec.EntityTypes.Select(type => Describe(type, controlled.Contains(type.Name), reported.Contains(type.Name)))),
        };
    }

    private static JsonObject Describe(EntityType type, bool controlled, bool reported)
    {
        return new JsonObject
        {
            ["id"] = type.Id.Value,
            ["name"] = type.Name,
            ["solid"] = type.Body.Solid,
            ["locomotion"] = JsonNamingPolicy.SnakeCaseLower.ConvertName(type.Body.Locomotion.ToString()),
            ["color"] = Hex(type.Color),
            ["controlled"] = controlled,
            ["reported"] = reported,
            ["columns"] = Nodes(type.Columns.Select(c => new JsonObject { ["name"] = c.Name, ["dtype"] = DType(c.ElementType) })),
            ["reward_column"] = type.RewardColumn is { } reward ? type.ColumnName(reward) : null,
            ["observation_size"] = type.ObservationSize,
            ["sensors"] = Nodes(type.Sensors.Select((sensor, i) => new JsonObject
            {
                ["name"] = type.SensorNames[i],
                ["kind"] = sensor.Name,
                ["shape"] = Ints(sensor.Shape),
                ["offset"] = type.SensorHandles[i].Offset,
                ["size"] = type.SensorHandles[i].Size,
                ["properties"] = Properties(sensor.Properties),
            })),
            ["actuators"] = Nodes(type.Actuators.Select((actuator, i) => new JsonObject
            {
                ["code"] = i + 1,
                ["name"] = type.ActuatorNames[i],
                ["kind"] = actuator.Name,
                ["arguments"] = actuator.ArgumentCount,
                ["argument_names"] = actuator.ArgumentNames is { } names ? Strings(names) : null,
                ["properties"] = Properties(actuator.Properties),
            })),
        };
    }

    private static JsonNode Properties(IReadOnlyDictionary<string, object> properties) =>
        JsonSerializer.SerializeToNode(properties, ScenarioSettings.JsonOptions) ?? new JsonObject();

    private static JsonArray Nodes(IEnumerable<JsonNode> items) => new([.. items]);

    private static JsonArray Strings(IEnumerable<string> items) => new([.. items.Select(s => (JsonNode)s)]);

    private static JsonArray Ints(params IEnumerable<int> items) => new([.. items.Select(i => (JsonNode)i)]);

    private static string DType(Type type) => Type.GetTypeCode(type) switch
    {
        TypeCode.Single => "float32",
        TypeCode.Double => "float64",
        TypeCode.SByte => "int8",
        TypeCode.Byte => "uint8",
        TypeCode.Int16 => "int16",
        TypeCode.UInt16 => "uint16",
        TypeCode.Int32 => "int32",
        TypeCode.UInt32 => "uint32",
        TypeCode.Int64 => "int64",
        TypeCode.UInt64 => "uint64",
        TypeCode.Boolean => "bool",
        _ => type.Name,
    };

    private static string Hex(uint rgb) => $"#{rgb & 0xFFFFFF:x6}";
}
