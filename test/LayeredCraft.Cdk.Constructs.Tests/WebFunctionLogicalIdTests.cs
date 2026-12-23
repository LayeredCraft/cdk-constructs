using System.Collections.Generic;
using Amazon.CDK.AWS.S3;
using Amazon.CDK.Assertions;
using AwesomeAssertions;
using LayeredCraft.Cdk.Constructs.Models;
using LayeredCraft.Cdk.Constructs.Testing;
// Amazon.CDK.Lib adds same-named Web Function types to Amazon.CDK.AWS.Lambda;
// these aliases keep this library's own types unambiguous.
using WebFunctionAuthType = LayeredCraft.Cdk.Constructs.Models.WebFunctionAuthType;
using WebFunctionCode = LayeredCraft.Cdk.Constructs.Models.WebFunctionCode;
using WebFunctionEndpointOptions = LayeredCraft.Cdk.Constructs.Models.WebFunctionEndpointOptions;

namespace LayeredCraft.Cdk.Constructs.Tests;

/// <summary>
/// Pins the generated CloudFormation logical IDs of every resource a <see cref="WebFunctionConstruct"/>
/// owns for a representative stack. Consumers have deployed these stacks, so the logical IDs are part of
/// the compatibility contract: a change here is a resource replacement, not a refactor. This group asserts
/// the IDs literally (rather than by resource name) so the guarantee cannot regress silently, for example
/// when the construct is re-implemented on top of a different (L2) implementation.
/// </summary>
[Collection("CDK Tests")]
public class WebFunctionLogicalIdTests
{
    private const string FunctionLogicalId = "webfunctionFunction46F1F768";
    private const string ExecutionRoleLogicalId = "webfunctionExecutionRole7793F0D5";
    private const string LogGroupLogicalId = "webfunctionLogGroup5C9D8E36";
    private const string LocalLogGroupLogicalId = "webfunctionLocalLogGroup42143EB1";
    private const string RevisionLogicalId = "webfunctionRevisionB2BF6DC1";
    private const string DefaultEndpointLogicalId = "webfunctionDefaultEndpoint8A7C111C";
    private const string PublicEndpointLogicalId = "webfunctionpublicA3203CC5";
    private const string ResourcePolicyLogicalId = "webfunctionResourcePolicy42508DAE";

    [Fact]
    public void Construct_ShouldUseStableLogicalIds()
    {
        var (_, stack) = CdkTestHelper.CreateTestStack("golden-web-function");

        var artifacts = Bucket.FromBucketName(stack, "Artifacts", "golden-artifacts");

        var construct = new WebFunctionConstruct(stack, "web-function", new WebFunctionConstructProps
        {
            FunctionName = "golden-web-function",
            Code = WebFunctionCode.FromBucket(
                artifacts,
                "app.zip",
                new WebFunctionCodeFromBucketOptions { BucketPolicy = WebFunctionCodeBucketPolicy.ExternallyManaged }),
            Endpoint = new WebFunctionEndpointOptions { AuthType = WebFunctionAuthType.IamAuth },
        });

        construct.AddEndpoint("public", new WebFunctionEndpointOptions
        {
            EndpointName = "public",
            AuthType = WebFunctionAuthType.ApplicationManaged,
        });

        construct.DefaultEndpoint.GrantCloudFrontInvoke(
            "arn:aws:cloudfront::123456789012:distribution/E1111111111111");

        var resources = Resources(Template.FromStack(stack).ToJSON());

        resources.Should().ContainKey(FunctionLogicalId).WhoseValue.Should().Be("AWS::Lambda::WebFunction");
        resources.Should().ContainKey(ExecutionRoleLogicalId).WhoseValue.Should().Be("AWS::IAM::Role");
        resources.Should().ContainKey(LogGroupLogicalId).WhoseValue.Should().Be("AWS::Logs::LogGroup");
        resources.Should().ContainKey(LocalLogGroupLogicalId).WhoseValue.Should().Be("AWS::Logs::LogGroup");
        resources.Should().ContainKey(RevisionLogicalId).WhoseValue.Should().Be("AWS::Lambda::WebFunctionRevision");
        resources.Should().ContainKey(DefaultEndpointLogicalId).WhoseValue.Should().Be("AWS::Lambda::WebFunctionEndpoint");
        resources.Should().ContainKey(PublicEndpointLogicalId).WhoseValue.Should().Be("AWS::Lambda::WebFunctionEndpoint");
        resources.Should().ContainKey(ResourcePolicyLogicalId).WhoseValue.Should().Be("AWS::Lambda::ResourcePolicy");
    }

    private static Dictionary<string, string> Resources(IDictionary<string, object> template)
    {
        var resources = new Dictionary<string, string>();

        if (template.TryGetValue("Resources", out var value) && value is IDictionary<string, object> map)
        {
            foreach (var (logicalId, resource) in map)
            {
                if (resource is IDictionary<string, object> resourceMap
                    && resourceMap.TryGetValue("Type", out var type)
                    && type is string typeName)
                {
                    resources[logicalId] = typeName;
                }
            }
        }

        return resources;
    }
}
