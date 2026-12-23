using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.CDK;
using Amazon.CDK.Assertions;
using AwesomeAssertions;
using LayeredCraft.Cdk.Constructs.Testing;
using LayeredCraft.Cdk.Constructs.Tests.TestKit.Golden;

namespace LayeredCraft.Cdk.Constructs.Tests;

/// <summary>
/// Executable deployment-compatibility contract for the Web Function L2 migration. For every golden scenario it
/// compares the pre-L2 template (checked in under <c>GoldenTemplates/legacy-l1</c>, captured from the L1
/// implementation) against the template the current construct synthesizes, and asserts:
/// <list type="bullet">
///   <item><description>the set of logical ids is identical (no resource added, removed or renamed);</description></item>
///   <item><description>every resource has the same type;</description></item>
///   <item><description>every resource is identical apart from <c>DependsOn</c> and resource order — this covers the
///   physical-name properties (<c>FunctionName</c>, <c>EndpointName</c>, <c>LogGroupName</c>, role names) because
///   they are ordinary properties;</description></item>
///   <item><description>a resource may only <em>gain</em> <c>DependsOn</c> entries, never lose one.</description></item>
/// </list>
/// </summary>
/// <remarks>
/// The comparison treats a <c>Ref</c> or <c>Fn::GetAtt</c> that resolves to the Web Function's literal name as
/// equal to that literal. The native L2 expresses the revision's and endpoints' <c>FunctionName</c> as a reference
/// to the function; the pre-L2 implementation used the literal name. Both resolve to the same physical function,
/// so they are equivalent. The construct pins the literal again for compatibility, and this normalization keeps the
/// equivalence explicit and enforced even if that pin is ever dropped.
/// </remarks>
[Collection("CDK Tests")]
public class WebFunctionGoldenCompatibilityTests
{
    public static IEnumerable<object[]> Scenarios =>
        WebFunctionGoldenScenarios.All.Keys.Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void Scenario_ShouldPreserveTheDeploymentContract(string scenario)
    {
        var (_, stack) = CdkTestHelper.CreateTestStack("golden-web-function");
        WebFunctionGoldenScenarios.All[scenario](stack);

        var actual = (JsonObject)JsonNode.Parse(Normalize(Template.FromStack(stack).ToJSON()))!;
        var legacy = (JsonObject)JsonNode.Parse(File.ReadAllText(LegacyPath(scenario)))!;

        var legacyResources = (JsonObject)legacy["Resources"]!;
        var actualResources = (JsonObject)actual["Resources"]!;

        var functionLogicalId = FunctionLogicalId(legacyResources);
        var functionName = FunctionName(legacyResources, functionLogicalId);

        actualResources.Select(entry => entry.Key)
            .Should().BeEquivalentTo(
                legacyResources.Select(entry => entry.Key),
                $"'{scenario}' must not add, remove or rename a resource");

        foreach (var (logicalId, legacyValue) in legacyResources)
        {
            var legacyResource = (JsonObject)legacyValue!;
            var actualResource = (JsonObject)actualResources[logicalId]!;

            actualResource["Type"]!.GetValue<string>()
                .Should().Be(legacyResource["Type"]!.GetValue<string>(), $"resource '{logicalId}' must keep its type");

            Canonical(actualResource, functionLogicalId, functionName)
                .Should().Be(
                    Canonical(legacyResource, functionLogicalId, functionName),
                    $"resource '{logicalId}' must be unchanged apart from DependsOn and resource order");

            var legacyDependencies = DependsOn(legacyResource);
            if (legacyDependencies.Count > 0)
            {
                DependsOn(actualResource)
                    .Should().Contain(
                        legacyDependencies,
                        $"resource '{logicalId}' must not drop a dependency");
            }
        }
    }

    private static string LegacyPath(string scenario)
        => Path.Join(CdkTestHelper.GetTestAssetPath("GoldenTemplates"), "legacy-l1", scenario + ".json");

    private static string FunctionLogicalId(JsonObject resources)
        => resources
            .Where(entry => ((JsonObject)entry.Value!)["Type"]!.GetValue<string>() == "AWS::Lambda::WebFunction")
            .Select(entry => entry.Key)
            .Single();

    private static string FunctionName(JsonObject resources, string functionLogicalId)
        => ((JsonObject)resources[functionLogicalId]!)["Properties"]!["FunctionName"]!.GetValue<string>();

    private static IReadOnlyList<string> DependsOn(JsonObject resource)
    {
        if (resource["DependsOn"] is not JsonNode dependsOn)
            return [];

        return dependsOn is JsonArray array
            ? array.Select(item => item!.GetValue<string>()).ToList()
            : [dependsOn.GetValue<string>()];
    }

    private static string Canonical(JsonObject resource, string functionLogicalId, string functionName)
    {
        var clone = (JsonObject)resource.DeepClone();
        clone.Remove("DependsOn");
        _ = ReplaceFunctionReferences(clone, functionLogicalId, functionName);
        return clone.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    // Replaces a { Ref: fn } / { Fn::GetAtt: [fn, FunctionArn] } node with the literal function name. The
    // replacement happens in the parent so a reference and the literal normalize to the same node.
    private static JsonNode? ReplaceFunctionReferences(JsonNode? node, string functionLogicalId, string functionName)
    {
        switch (node)
        {
            case JsonObject map when IsFunctionReference(map, functionLogicalId):
                return JsonValue.Create(functionName);
            case JsonObject map:
                foreach (var key in map.Select(entry => entry.Key).ToList())
                {
                    var child = map[key];
                    var replaced = ReplaceFunctionReferences(child, functionLogicalId, functionName);
                    if (!ReferenceEquals(child, replaced))
                        map[key] = replaced;
                }

                return map;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    var child = array[i];
                    var replaced = ReplaceFunctionReferences(child, functionLogicalId, functionName);
                    if (!ReferenceEquals(child, replaced))
                        array[i] = replaced;
                }

                return array;
            default:
                return node;
        }
    }

    private static bool IsFunctionReference(JsonObject map, string functionLogicalId)
    {
        if (map.Count != 1)
            return false;

        if (map["Ref"]?.GetValue<string>() == functionLogicalId)
            return true;

        return map["Fn::GetAtt"] is JsonArray { Count: 2 } getAtt
               && getAtt[0]?.GetValue<string>() == functionLogicalId
               && getAtt[1]?.GetValue<string>() == "FunctionArn";
    }

    private static string Normalize(IDictionary<string, object> template)
    {
        var options = new JsonSerializerOptions { WriteIndented = false };
        var root = (JsonObject)JsonSerializer.SerializeToNode(template, options)!;

        if (root["Parameters"] is JsonObject parameters)
        {
            parameters.Remove("BootstrapVersion");
            if (parameters.Count == 0)
                root.Remove("Parameters");
        }

        root.Remove("Rules");

        if (root["Resources"] is JsonObject resources)
        {
            foreach (var (logicalId, value) in resources.ToList())
            {
                if (value is not JsonObject resource)
                    continue;

                if (resource["Type"]?.GetValue<string>() == "AWS::CDK::Metadata")
                {
                    resources.Remove(logicalId);
                    continue;
                }

                resource.Remove("Metadata");
            }
        }

        return Regex.Replace(root.ToJsonString(options), "[0-9a-f]{64}", "<ASSET-HASH>");
    }
}
