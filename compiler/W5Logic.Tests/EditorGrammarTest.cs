using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using W5Logic.Cli;

namespace W5Logic.Tests;

/// <summary>
/// The TextMate grammar of the VS Code extension matches the keyword and operator lists of the
/// w5logic grammar. Regenerate with <c>WW_GOLDEN_UPDATE=1</c>.
/// </summary>
[TestClass]
public class EditorGrammarTest
{
    private static string Root([CallerFilePath] string file = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    private static string FullPath(string path) => Path.Combine(Root(), path);

    [TestMethod]
    public void EditorGrammarIsUpToDate()
    {
        var yaml = File.ReadAllText(FullPath(EditorGrammar.YamlPath)).ReplaceLineEndings("\n");
        var newYaml = EditorGrammar.UpdateYaml(yaml);
        var json = EditorGrammar.ToJson(newYaml);
        if (Environment.GetEnvironmentVariable("WW_GOLDEN_UPDATE") == "1")
        {
            File.WriteAllText(FullPath(EditorGrammar.YamlPath), newYaml);
            File.WriteAllText(FullPath(EditorGrammar.JsonPath), json);
            Inconclusive("editor grammar written");
        }
        AreEqual(yaml, newYaml, $"{EditorGrammar.YamlPath} is outdated; regenerate it with WW_GOLDEN_UPDATE=1");
        AreEqual(File.ReadAllText(FullPath(EditorGrammar.JsonPath)).ReplaceLineEndings("\n"), json,
            $"{EditorGrammar.JsonPath} is outdated; regenerate it with WW_GOLDEN_UPDATE=1");
    }

    /// <summary>
    /// Rough check of the JSON grammar: it parses and every regex compiles with .NET. VS Code uses
    /// Oniguruma, which accepts a little more, but the grammar only uses the common subset.
    /// </summary>
    [TestMethod]
    public void EditorGrammarRegexesCompile()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(FullPath(EditorGrammar.JsonPath)));
        var count = 0;
        var problems = new List<string>();
        void Visit(JsonElement element, string path)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                    {
                        if (property.Name is "match" or "begin" or "end" or "while")
                        {
                            count++;
                            try
                            {
                                _ = new Regex(property.Value.GetString()!);
                            }
                            catch (ArgumentException e)
                            {
                                problems.Add($"{path}.{property.Name}: {e.Message}");
                            }
                        }
                        else
                            Visit(property.Value, $"{path}.{property.Name}");
                    }
                    break;
                case JsonValueKind.Array:
                    var i = 0;
                    foreach (var item in element.EnumerateArray())
                        Visit(item, $"{path}[{i++}]");
                    break;
            }
        }
        Visit(document.RootElement, "$");
        IsTrue(count > 20);
        AreEqual("", string.Join("\n", problems));
    }
}
