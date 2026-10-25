using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace SmartVoxels.Server;

/// <summary>One setting of a scenario as a client sees it. <paramref name="Type"/> is int, float, bool, str or list[...].</summary>
public sealed record SettingInfo(string Name, string Type, JsonNode? Default, string Description, IReadOnlyList<string>? Choices);

/// <summary>
/// Turns a scenario's settings class into a schema clients can read, and client JSON back into a settings object.
/// Properties are snake_case; unknown names and wrong types are rejected with a message naming the setting.
/// </summary>
public static class ScenarioSettings
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    public static IReadOnlyList<SettingInfo> Describe(Type settingsType)
    {
        var defaults = JsonSerializer.SerializeToNode(Activator.CreateInstance(settingsType), settingsType, JsonOptions)!.AsObject();
        return JsonOptions.GetTypeInfo(settingsType).Properties
            .Select(p => new SettingInfo(
                p.Name,
                TypeLabel(p.PropertyType),
                defaults[p.Name]?.DeepClone(),
                p.AttributeProvider?.GetCustomAttributes(typeof(DescriptionAttribute), inherit: true).OfType<DescriptionAttribute>().FirstOrDefault()?.Description ?? "",
                Choices(p.PropertyType)))
            .ToList();
    }

    /// <summary>Settings object from client values; missing settings keep their defaults.</summary>
    public static object Bind(Type settingsType, JsonObject? values, string scenario)
    {
        if (values is null || values.Count == 0)
        {
            return Activator.CreateInstance(settingsType)!;
        }

        var known = Describe(settingsType);
        foreach (var (name, _) in values)
        {
            if (!known.Any(s => s.Name == name))
            {
                throw new ArgumentException(
                    $"Scenario '{scenario}' has no setting '{name}'. Settings: {string.Join(", ", known.Select(s => s.Name))}.");
            }
        }

        try
        {
            return values.Deserialize(settingsType, JsonOptions)!;
        }
        catch (JsonException e) when (e.Path is ['$', '.', .. var name] && known.FirstOrDefault(s => s.Name == name) is { } setting)
        {
            throw new ArgumentException(
                $"Setting '{name}' of scenario '{scenario}' must be {setting.Type}, got {values[name]?.ToJsonString() ?? "null"}.", e);
        }
    }

    public static JsonObject ToJson(object settings) =>
        JsonSerializer.SerializeToNode(settings, settings.GetType(), JsonOptions)!.AsObject();

    private static string TypeLabel(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(bool)) return "bool";
        if (type == typeof(string) || type.IsEnum) return "str";
        if (type == typeof(float) || type == typeof(double) || type == typeof(decimal)) return "float";
        if (type.IsPrimitive) return "int";
        if (ElementType(type) is { } element) return $"list[{TypeLabel(element)}]";
        return "object";
    }

    private static Type? ElementType(Type type) =>
        type.IsArray ? type.GetElementType()
        : type.GetInterfaces().Append(type).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];

    private static IReadOnlyList<string>? Choices(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsEnum ? Enum.GetNames(type).Select(JsonNamingPolicy.SnakeCaseLower.ConvertName).ToList() : null;
    }
}
