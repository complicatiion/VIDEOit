using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace VIDEOit.Core.Tests;

/// <summary>
/// Every text key the interface uses exists in English and German; keys nobody references any more are listed (not an error –
/// some keys are built at runtime, e.g. look names).
/// </summary>
public sealed partial class StringKeyTests(ITestOutputHelper output)
{
    private static string AppFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "VIDEOit.App")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("src/VIDEOit.App"), "src", "VIDEOit.App");
    }

    [Fact]
    public void UsedKeysExistInBothLanguages()
    {
        var app = AppFolder();
        var strings = File.ReadAllText(Path.Combine(app, "Localization", "Strings.cs"));
        var de = strings.IndexOf("De = new", StringComparison.Ordinal);
        Assert.True(de > 0);
        var en = KeyRegex().Matches(strings[..de]).Select(m => m.Groups[1].Value).ToHashSet();
        var ger = KeyRegex().Matches(strings[de..]).Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Empty(en.Except(ger));
        Assert.Empty(ger.Except(en));

        var themeKeys = Directory.EnumerateFiles(app, "*.axaml", SearchOption.AllDirectories)
            .SelectMany(f => XKeyRegex().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)).ToHashSet();
        var axaml = Directory.EnumerateFiles(app, "*.axaml", SearchOption.AllDirectories).Where(f => !f.Contains("obj")).ToList();
        var used = new HashSet<string>();
        foreach (var f in axaml)
        {
            foreach (Match m in DynamicRegex().Matches(File.ReadAllText(f)))
            {
                var key = m.Groups[1].Value;
                if (!themeKeys.Contains(key) && !key.StartsWith("System", StringComparison.Ordinal) && !key.StartsWith("Brush", StringComparison.Ordinal))
                {
                    used.Add(key);
                }
            }
        }

        var code = Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.EndsWith("Strings.cs", StringComparison.Ordinal))
            .Select(File.ReadAllText).ToList();
        foreach (var text in code)
        {
            foreach (Match m in LocRegex().Matches(text))
            {
                used.Add(m.Groups[1].Value);
            }
        }

        var missing = used.Where(k => !en.Contains(k)).Order().ToList();
        Assert.True(missing.Count == 0, "missing text keys: " + string.Join(", ", missing));

        // Unused: not referenced literally anywhere (keys built at runtime show up here too).
        var all = string.Join("\n", code) + string.Join("\n", axaml.Select(File.ReadAllText));
        var unused = en.Where(k => !all.Contains('"' + k + '"', StringComparison.Ordinal) && !all.Contains(k + "}", StringComparison.Ordinal)
                                   && !all.Contains("DynamicResource " + k, StringComparison.Ordinal)).Order().ToList();
        output.WriteLine($"{en.Count} keys, {used.Count} used literally, {unused.Count} not referenced literally:");
        output.WriteLine(string.Join(", ", unused));
    }

    [GeneratedRegex(@"^\s*\[""([A-Za-z0-9]+)""\]\s*=", RegexOptions.Multiline)]
    private static partial Regex KeyRegex();

    [GeneratedRegex(@"x:Key=""([A-Za-z0-9]+)""")]
    private static partial Regex XKeyRegex();

    [GeneratedRegex(@"DynamicResource ([A-Za-z0-9]+)")]
    private static partial Regex DynamicRegex();

    [GeneratedRegex(@"Loc\.(?:T|F)\(""([A-Za-z0-9]+)""")]
    private static partial Regex LocRegex();
}
