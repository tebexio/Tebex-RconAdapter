using System.Reflection;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace Tebex.Tests;

/// <summary>
/// Traceability gate: fails on any GAP (a test without a requirement, or a requirement without a test) and writes the
/// traceability matrix to traceability-matrix.md in the test output folder (not committed).
/// </summary>
public class TraceabilityTests
{
    private readonly ITestOutputHelper _output;

    public TraceabilityTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static Dictionary<string, List<string>> RequirementsByTest()
    {
        var map = new Dictionary<string, List<string>>();
        var tests = typeof(TraceabilityTests).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttributes<FactAttribute>(inherit: true).Any()); // TheoryAttribute derives from Fact

        foreach (var method in tests)
        {
            var ids = method.GetCustomAttributesData()
                .Where(a => a.AttributeType == typeof(TraitAttribute)
                            && a.ConstructorArguments.Count == 2
                            && (string?)a.ConstructorArguments[0].Value == Requirements.Trait)
                .Select(a => (string)a.ConstructorArguments[1].Value!)
                .ToList();
            map[$"{method.DeclaringType!.Name}.{method.Name}"] = ids;
        }

        return map;
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.TRACE_001)]
    public void EveryTestTracesToARequirement_AndEveryRequirementHasATest()
    {
        var byTest = RequirementsByTest();
        var gaps = new List<string>();

        foreach (var (test, ids) in byTest)
        {
            if (ids.Count == 0)
            {
                gaps.Add($"GAP: test {test} has no requirement");
            }

            foreach (var id in ids.Where(id => !Requirements.Registry.ContainsKey(id)))
            {
                gaps.Add($"GAP: test {test} references unknown requirement {id}");
            }
        }

        foreach (var id in Requirements.Registry.Keys)
        {
            if (!byTest.Values.Any(ids => ids.Contains(id)))
            {
                gaps.Add($"GAP: requirement {id} has no test");
            }
        }

        string matrix = BuildMatrix(byTest);
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "traceability-matrix.md"), matrix);
        _output.WriteLine(matrix);

        Assert.True(gaps.Count == 0, string.Join(Environment.NewLine, gaps));
    }

    private static string BuildMatrix(Dictionary<string, List<string>> byTest)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Traceability Matrix");
        sb.AppendLine();
        sb.AppendLine("| Requirement | Description | Tests |");
        sb.AppendLine("|---|---|---|");
        foreach (var (id, description) in Requirements.Registry.OrderBy(r => r.Key))
        {
            var tests = byTest.Where(t => t.Value.Contains(id)).Select(t => t.Key).OrderBy(t => t).ToList();
            string cell = tests.Count == 0 ? "**GAP**" : string.Join("<br>", tests);
            sb.AppendLine($"| {id} | {description} | {cell} |");
        }

        return sb.ToString();
    }
}
