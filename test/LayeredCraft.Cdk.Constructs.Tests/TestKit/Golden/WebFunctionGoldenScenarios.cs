using System;
using System.Collections.Generic;
using Amazon.CDK;
using Amazon.CDK.AWS.CloudFront;
using Amazon.CDK.AWS.IAM;
using Amazon.CDK.AWS.Lambda;
using Amazon.CDK.AWS.Logs;
using Amazon.CDK.AWS.S3;
using LayeredCraft.Cdk.Constructs.Models;
using WebFunctionAuthType = LayeredCraft.Cdk.Constructs.Models.WebFunctionAuthType;
using WebFunctionCode = LayeredCraft.Cdk.Constructs.Models.WebFunctionCode;
using WebFunctionEndpointOptions = LayeredCraft.Cdk.Constructs.Models.WebFunctionEndpointOptions;
using WebFunctionEndpointType = LayeredCraft.Cdk.Constructs.Models.WebFunctionEndpointType;

namespace LayeredCraft.Cdk.Constructs.Tests.TestKit.Golden;

/// <summary>
/// Builds the representative <see cref="WebFunctionConstruct"/> stacks that the golden-template tests pin. The
/// scenarios are shared by <see cref="WebFunctionConstructGoldenTemplateTests"/> (byte-level goldens) and the
/// deployment-compatibility tests (semantic old-vs-new comparison) so the two always exercise the same shapes.
/// </summary>
internal static class WebFunctionGoldenScenarios
{
    internal static readonly IReadOnlyDictionary<string, Action<Stack>> All =
        new Dictionary<string, Action<Stack>>(StringComparer.Ordinal)
        {
            ["web-function-default"] = BuildDefault,
            ["web-function-application-managed"] = BuildApplicationManaged,
            ["web-function-use-log-group"] = BuildUseLogGroup,
            ["web-function-owned-bucket"] = BuildOwnedBucket,
            ["web-function-externally-managed"] = BuildExternallyManaged,
            ["web-function-multi-endpoint"] = BuildMultiEndpoint,
            ["web-function-invoke-grants"] = BuildInvokeGrants,
            ["web-function-cloudfront-oac"] = BuildCloudFrontOac,
        };

    internal static void BuildDefault(Stack stack)
    {
        var artifacts = Bucket.FromBucketName(stack, "Artifacts", "golden-artifacts");

        _ = new WebFunctionConstruct(stack, "web-function", new WebFunctionConstructProps
        {
            FunctionName = "golden-web-function",
            Code = WebFunctionCode.FromBucket(
                artifacts,
                "app.zip",
                new WebFunctionCodeFromBucketOptions { BucketPolicy = WebFunctionCodeBucketPolicy.ExternallyManaged }),
            Endpoint = new WebFunctionEndpointOptions { AuthType = WebFunctionAuthType.IamAuth },
        });
    }

    internal static void BuildApplicationManaged(Stack stack)
    {
        var artifacts = Bucket.FromBucketName(stack, "Artifacts", "golden-artifacts");

        _ = new WebFunctionConstruct(stack, "web-function", new WebFunctionConstructProps
        {
            FunctionName = "golden-web-function",
            Code = WebFunctionCode.FromBucket(
                artifacts,
                "app.zip",
                new WebFunctionCodeFromBucketOptions { BucketPolicy = WebFunctionCodeBucketPolicy.ExternallyManaged }),
            Endpoint = new WebFunctionEndpointOptions { AuthType = WebFunctionAuthType.ApplicationManaged },
            Logs = WebFunctionLogs.ServiceDefault(),
        });
    }

    internal static void BuildUseLogGroup(Stack stack)
    {
        var artifacts = Bucket.FromBucketName(stack, "Artifacts", "golden-artifacts");

        var logGroup = new LogGroup(stack, "ExistingLogGroup", new LogGroupProps
        {
            LogGroupName = "/custom/web/logs",
        });

        var role = new Role(stack, "SuppliedRole", new RoleProps
        {
            AssumedBy = new ServicePrincipal("lambda.amazonaws.com"),
        });

        _ = new WebFunctionConstruct(stack, "web-function", new WebFunctionConstructProps
        {
            FunctionName = "golden-web-function",
            Code = WebFunctionCode.FromBucket(
                artifacts,
                "app.zip",
                new WebFunctionCodeFromBucketOptions { BucketPolicy = WebFunctionCodeBucketPolicy.ExternallyManaged }),
            Endpoint = new WebFunctionEndpointOptions
            {
                EndpointName = "default",
                AuthType = WebFunctionAuthType.IamAuth,
            },
            EnvironmentVariables = new Dictionary<string, string> { ["TABLE_NAME"] = "golden-table" },
            Logs = WebFunctionLogs.Use(logGroup),
            Role = role,
            ApplicationLogLevel = ApplicationLogLevel.INFO,
            SystemLogLevel = SystemLogLevel.WARN,
        });
    }

    internal static void BuildOwnedBucket(Stack stack)
    {
        var artifacts = new Bucket(stack, "Artifacts", new BucketProps { Versioned = true });

        _ = new WebFunctionConstruct(stack, "web-function", new WebFunctionConstructProps
        {
            FunctionName = "golden-web-function",
            Code = WebFunctionCode.FromBucket(
                artifacts,
                "app-v2.zip",
                new WebFunctionCodeFromBucketOptions { ObjectVersion = "version-1" }),
            Endpoint = new WebFunctionEndpointOptions { AuthType = WebFunctionAuthType.IamAuth },
        });
    }

    internal static void BuildExternallyManaged(Stack stack)
    {
        var artifacts = Bucket.FromBucketName(stack, "Artifacts", "golden-artifacts");

        _ = new WebFunctionConstruct(stack, "web-function", new WebFunctionConstructProps
        {
            FunctionName = "golden-web-function",
            Code = WebFunctionCode.FromBucket(
                artifacts,
                "app.zip",
                new WebFunctionCodeFromBucketOptions { BucketPolicy = WebFunctionCodeBucketPolicy.ExternallyManaged }),
            Endpoint = new WebFunctionEndpointOptions
            {
                EndpointName = "public",
                AuthType = WebFunctionAuthType.IamAuth,
                EndpointType = WebFunctionEndpointType.MultiRegion,
                Regions = ["us-west-2"],
                MaxEnvironments = 10,
                RateLimit = 500,
                Description = "Public endpoint",
            },
        });
    }

    internal static void BuildMultiEndpoint(Stack stack)
    {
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
        construct.DefaultEndpoint.GrantCloudFrontInvoke(
            "arn:aws:cloudfront::123456789012:distribution/E2222222222222");
    }

    internal static void BuildInvokeGrants(Stack stack)
    {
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

        var sameAccountRole = new Role(stack, "SameAccountCaller", new RoleProps
        {
            AssumedBy = new ServicePrincipal("lambda.amazonaws.com"),
        });

        construct.DefaultEndpoint.GrantInvoke(sameAccountRole);

        var partnerRole = Role.FromRoleArn(stack, "PartnerCaller", "arn:aws:iam::222233334444:role/partner");
        construct.DefaultEndpoint.GrantInvoke(
            partnerRole,
            new WebFunctionInvokeGrantOptions { CallerPolicy = WebFunctionCallerPolicy.ExternallyManaged });
    }

    internal static void BuildCloudFrontOac(Stack stack)
    {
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

        var origin = WebFunctionOrigin.WithOriginAccessControl(construct.DefaultEndpoint);

        _ = new Amazon.CDK.AWS.CloudFront.Distribution(stack, "distribution", new DistributionProps
        {
            DefaultBehavior = new BehaviorOptions
            {
                Origin = origin,
                CachePolicy = CachePolicy.CACHING_DISABLED,
                OriginRequestPolicy = OriginRequestPolicy.ALL_VIEWER_EXCEPT_HOST_HEADER,
            },
            AdditionalBehaviors = new Dictionary<string, IBehaviorOptions>
            {
                ["/_next/static/*"] = new BehaviorOptions
                {
                    Origin = origin,
                    CachePolicy = CachePolicy.CACHING_OPTIMIZED,
                },
            },
        });
    }
}
