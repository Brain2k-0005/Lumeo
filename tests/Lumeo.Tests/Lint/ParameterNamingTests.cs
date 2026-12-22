using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Lumeo.Tests.Lint;

/// <summary>
/// Keeps component parameter names consistent across all Lumeo packages (#721). The rules are
/// written down in CONTRIBUTING.md under "Naming parameters".
/// </summary>
public class ParameterNamingTests
{
    // Not states: a predicate or an answer to a question reads better with "Is".
    private static readonly HashSet<string> IsAllowed = ["IsDateDisabled", "IsValid", "IsValidConnection", "IsTabStop"];

    // The length of a recording, in seconds like the browser's own media elements.
    private static readonly HashSet<string> MediaLength = ["ChapterRail.Duration", "TrimRange.Duration"];

    private static IEnumerable<PropertyInfo> AllParameters()
    {
        var dir = Path.GetDirectoryName(typeof(Lumeo.Button).Assembly.Location)!;
        return Directory.GetFiles(dir, "Lumeo*.dll")
            .Where(f => !Path.GetFileName(f).Contains("Tests") && !Path.GetFileName(f).StartsWith("Lumeo.Icons"))
            .Select(Assembly.LoadFrom)
            .SelectMany(a => a.GetExportedTypes())
            .Where(t => typeof(IComponent).IsAssignableFrom(t))
            .SelectMany(t => t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(p => p.GetCustomAttribute<ParameterAttribute>() is not null);
    }

    private static string? Problem(PropertyInfo p) => p.Name switch
    {
        var n when Regex.IsMatch(n, "^Is[A-Z]") && !IsAllowed.Contains(n) => "drop the Is prefix",
        var n when Regex.IsMatch(n, "^On[A-Z].*Change$") && n != "OnChange" => "events that report a change end in Changed",
        var n when Regex.IsMatch(n, "Ms$") => "milliseconds are the default unit and carry no suffix",
        var n when Regex.IsMatch(n, "(Duration|Delay|Interval)$") && p.PropertyType == typeof(double)
            && !MediaLength.Contains($"{p.DeclaringType!.Name}.{n}") => "a time in seconds ends in Seconds",
        "Readonly" or "ReadonlyChanged" => "spell it ReadOnly",
        "AutoPlay" => "spell it Autoplay",
        _ => null,
    };

    [Fact]
    public void Parameters_Follow_The_Naming_Rules()
    {
        var all = AllParameters().ToList();
        Assert.True(all.Count > 3000, $"only {all.Count} parameters found, the scan is broken");

        var bad = all.Where(p => p.GetCustomAttribute<ObsoleteAttribute>() is null)
            .Select(p => (p, why: Problem(p)))
            .Where(x => x.why is not null)
            .Select(x => $"{x.p.DeclaringType!.Name}.{x.p.Name}: {x.why}");

        Assert.Empty(bad);
    }

    [Fact]
    public void Every_Obsolete_Alias_Writes_To_Its_Replacement()
    {
        var aliases = AllParameters()
            .Select(p => (p, m: Regex.Match(p.GetCustomAttribute<ObsoleteAttribute>()?.Message ?? "", @"^Use (\w+) instead")))
            .Where(x => x.m.Success)
            .ToList();
        Assert.True(aliases.Count > 100, $"only {aliases.Count} aliases found");

        foreach (var (old, m) in aliases)
        {
            var type = old.DeclaringType!;
            if (type.IsGenericTypeDefinition)
                type = type.MakeGenericType(type.GetGenericArguments().Select(_ => typeof(string)).ToArray());
            var oldProp = type.GetProperty(old.Name)!;
            var newProp = type.GetProperty(m.Groups[1].Value);
            Assert.True(newProp is not null, $"{type.Name}.{old.Name} points to a missing {m.Groups[1].Value}");
            Assert.Equal(oldProp.PropertyType, newProp!.PropertyType);

            if (type.IsAbstract) continue;
            var component = Activator.CreateInstance(type)!;
            var value = Sample(oldProp.PropertyType, newProp.GetValue(component));
            oldProp.SetValue(component, value);
            Assert.True(Equals(value, newProp.GetValue(component)), $"{type.Name}.{old.Name} does not reach {newProp.Name}");
        }
    }

    private static object? Sample(Type type, object? current)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        if (t == typeof(bool)) return !(current as bool? ?? false);
        if (t == typeof(EventCallback)) return new EventCallback(null, (Action)(() => { }));
        if (t == typeof(int)) return 1234;
        if (t == typeof(long)) return 1234L;
        if (t == typeof(double)) return 12.5;
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(EventCallback<>))
            return Activator.CreateInstance(t, null, (Action)(() => { }));
        if (t == typeof(Func<FilterQueryChange, bool>)) return (Func<FilterQueryChange, bool>)(_ => true);
        throw new NotSupportedException($"add a sample value for {type}");
    }
}
