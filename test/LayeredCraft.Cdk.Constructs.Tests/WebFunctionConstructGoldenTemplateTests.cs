using Amazon.CDK;
using LayeredCraft.Cdk.Constructs.Testing;
using LayeredCraft.Cdk.Constructs.Tests.TestKit.Golden;

namespace LayeredCraft.Cdk.Constructs.Tests;

/// <summary>
/// Golden-template compatibility tests for <see cref="WebFunctionConstruct"/> (design §12.4, §15). Each case pins
/// the complete synthesized CloudFormation template for a representative configuration.
/// </summary>
[Collection("CDK Tests")]
public class WebFunctionConstructGoldenTemplateTests
{
    [Fact]
    public void WebFunction_Defaults_ShouldMatchGoldenTemplate()
        => AssertMatches("web-function-default", WebFunctionGoldenScenarios.BuildDefault);

    [Fact]
    public void WebFunction_ApplicationManaged_WithServiceDefaultLogs_ShouldMatchGoldenTemplate()
        => AssertMatches("web-function-application-managed", WebFunctionGoldenScenarios.BuildApplicationManaged);

    [Fact]
    public void WebFunction_UseLogGroup_WithSuppliedRole_ShouldMatchGoldenTemplate()
        => AssertMatches("web-function-use-log-group", WebFunctionGoldenScenarios.BuildUseLogGroup);

    [Fact]
    public void WebFunction_OwnedBucket_WithAutomaticPolicy_ShouldMatchGoldenTemplate()
        => AssertMatches("web-function-owned-bucket", WebFunctionGoldenScenarios.BuildOwnedBucket);

    [Fact]
    public void WebFunction_ExternallyManagedBucket_WithMultiRegionEndpoint_ShouldMatchGoldenTemplate()
        => AssertMatches("web-function-externally-managed", WebFunctionGoldenScenarios.BuildExternallyManaged);

    [Fact]
    public void WebFunction_MultiEndpointWithCloudFrontGrants_ShouldMatchGoldenTemplate()
        => AssertMatches("web-function-multi-endpoint", WebFunctionGoldenScenarios.BuildMultiEndpoint);

    [Fact]
    public void WebFunction_InvokeGrants_ShouldMatchGoldenTemplate()
        => AssertMatches("web-function-invoke-grants", WebFunctionGoldenScenarios.BuildInvokeGrants);

    [Fact]
    public void WebFunction_CloudFrontOacOrigin_ShouldMatchGoldenTemplate()
        => AssertMatches("web-function-cloudfront-oac", WebFunctionGoldenScenarios.BuildCloudFrontOac);

    private static void AssertMatches(string scenario, System.Action<Stack> build)
    {
        var (_, stack) = CdkTestHelper.CreateTestStack("golden-web-function");
        build(stack);
        GoldenTemplate.AssertMatches(stack, scenario + ".json");
    }
}
