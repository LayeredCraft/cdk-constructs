# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

This is a .NET library that provides reusable AWS CDK constructs for serverless applications and static websites. The library is designed specifically for LayeredCraft projects and includes:

- **Lambda Functions**: Comprehensive Lambda construct with integrated OpenTelemetry support, IAM management, and environment configuration
- **Web Functions**: AWS Lambda Web Functions served from an S3 artifact, with IAM or application-managed endpoints, endpoint-scoped grants, and CloudFront OAC origin integration
- **Static Sites**: Complete static website hosting with S3, CloudFront, SSL certificates, Route53 DNS, and optional API proxying

## Commands

### Build and Test
```bash
# Build the solution
dotnet build

# Run all tests (preferred method for xUnit v3)
dotnet run --project test/LayeredCraft.Cdk.Constructs.Tests/ --framework net10.0

# Run tests for a specific project
dotnet test test/LayeredCraft.Cdk.Constructs.Tests/

# Run a specific test
dotnet test --filter "Construct_ShouldCreateLambdaFunction"
```

### Package Management
```bash
# Restore packages
dotnet restore

# Add a package reference
dotnet add src/LayeredCraft.Cdk.Constructs/ package PackageName

# Add a test package reference
dotnet add test/LayeredCraft.Cdk.Constructs.Tests/ package PackageName
```

## Architecture

### Core Components

**LambdaFunctionConstruct** (`src/LayeredCraft.Cdk.Constructs/LambdaFunctionConstruct.cs`)
- Main CDK construct that creates Lambda functions with comprehensive configuration
- Automatically creates an IAM role whose logging policy is scoped to the construct's own log group (`logs:CreateLogStream`, `logs:PutLogEvents` on the log group ARN)
- Code from a local asset (`AssetPath`) or any `Code` source such as an S3 artifact (`Code.FromBucketV2`); exactly one is required
- Supports configurable OpenTelemetry layer integration via AWS managed layer (disabled by default)
- Configurable OTEL layer version and architecture (amd64/arm64)
- Supports AWS Lambda SnapStart for improved cold start performance
- Creates a version on every deployment and an alias (`AliasName`, default `live`); both are public (`Version`, `Alias`)
- Applies each `LambdaPermission` to its `Targets` (`LambdaPermissionTargets` flags; default alias only)

**WebFunctionConstruct** (`src/LayeredCraft.Cdk.Constructs/WebFunctionConstruct.cs`)
- Creates an AWS Lambda Web Function from a versioned S3 artifact (`WebFunctionCode.FromBucket`), plus its immutable revision, default endpoint, execution role (optional), logging (optional), and the function's **single** resource-based policy
- `WebFunctionLogs.Create` creates the centralized log group and its home-Region `.local` companion (defaults: 14 days and 3 days, shared removal policy); `Use(logGroup, companion)` accepts a caller-owned companion; `ServiceDefault()` creates neither. `WebFunctionConstruct.LocalLogGroup` exposes the managed or supplied companion, and warnings W1/W2 cover unmanaged and remote companions
- `WebFunctionEndpointConstruct` (`IWebFunctionEndpoint`) represents each endpoint; `AddEndpoint` adds more; `GrantInvoke` (identity- or resource-policy based) and `GrantCloudFrontInvoke` are endpoint-scoped
- `WebFunctionOrigin` returns a CloudFront `IOrigin` that configures origin access control (OAC) and the required resource-policy statement for `IamAuth` endpoints
- Workload-neutral: Next.js, ASP.NET Core, and Blazor Static SSR deploy through the same public API; the differences live in the artifacts and configuration only
- Built on AWS's own L2 `Amazon.CDK.AWS.Lambda.WebFunction` (exposed as `WebFunctionConstruct.Function`); the L2 creates the function, revision and endpoints, and the construct pins their logical ids back to the pre-L2 values with `OverrideLogicalId` (`WebFunctionLogicalIds`) so the CloudFormation shape is unchanged. Requires `Amazon.CDK.Lib` 2.279.0+. The execution role, log groups, resource policy, grants and CloudFront OAC helpers stay owned by the construct. `WebFunctionEndpointConstruct` is backed by the L2 endpoint. The semantic old-vs-new contract is enforced by `WebFunctionGoldenCompatibilityTests` against the legacy L1 goldens in `GoldenTemplates/legacy-l1/`

**StaticSiteConstruct** (`src/LayeredCraft.Cdk.Constructs/StaticSiteConstruct.cs`)
- Comprehensive CDK construct for static website hosting
- Creates S3 bucket with public access for website hosting
- Sets up CloudFront distribution with SSL certificate and custom error pages
- Configures Route53 DNS records for primary domain and alternates
- Supports optional API proxying via CloudFront behaviors for `/api/*` paths
- Includes automatic asset deployment with cache invalidation
- Exposes `SiteDomain` property containing the fully qualified domain name

**PrivateStaticAssetsConstruct** (`src/LayeredCraft.Cdk.Constructs/PrivateStaticAssetsConstruct.cs`)
- Immutable, versioned web assets in a private bucket (Block Public Access, SSE-S3, SSL-only, versioned, no website endpoint, retained by default)
- CloudFront with `S3BucketOrigin.WithOriginAccessControl` (bucket policy scoped to the distribution's `AWS:SourceArn`), HTTPS-only and `CACHING_OPTIMIZED` by default
- `BucketDeployment` with destination key prefix, `Prune` (default false), `RetainOnDelete` (default true), cache-control and optional invalidation paths
- Optional custom DNS (`PrivateStaticAssetsDomainOptions`), SPA routing and error responses; all off by default
- Exposes `Bucket`, `Distribution` and `DomainName`

**DynamoDbTableConstruct** (`src/LayeredCraft.Cdk.Constructs/DynamoDbTableConstruct.cs`)
- Comprehensive CDK construct for DynamoDB table creation and configuration
- Supports partition keys, sort keys, and global secondary indexes
- Configures DynamoDB streams for real-time data processing
- Includes time-to-live (TTL) attribute support for automatic data expiration
- Automatically generates CloudFormation outputs for table ARN, name, and stream ARN
- Provides `AttachStreamLambda` method for easy Lambda stream integration
- Supports both PAY_PER_REQUEST and PROVISIONED billing modes

**Configuration Models** (`src/LayeredCraft.Cdk.Constructs/Models/`)
- `LambdaFunctionConstructProps`: Main configuration interface and record for Lambda construct
- `LambdaPermission`: Record for defining Lambda invocation permissions; `Targets` (`LambdaPermissionTargets`) selects function, version and/or alias (default alias)
- `StaticSiteConstructProps`: Configuration interface and record for static site construct
- `PrivateStaticAssetsConstructProps`, `PrivateStaticAssetsDomainOptions`: configuration for the private static-assets construct
- `DynamoDbTableConstructProps`: Configuration interface and record for DynamoDB table construct
- `WebFunctionConstructProps`, `WebFunctionCode`/`WebFunctionCodeFromBucketOptions`/`WebFunctionCodeBucketPolicy`, `WebFunctionEndpointOptions`/`IWebFunctionEndpointOptions`, `WebFunctionEndpointAttributes`, `WebFunctionLogs`, `WebFunctionRuntime`, `WebFunctionAuthType`, `WebFunctionEndpointType`, `WebFunctionCallerPolicy`/`WebFunctionInvokeGrantOptions`, `WebFunctionOriginProps`/`WebFunctionOriginWithOacProps`/`WebFunctionOriginPermissions`: Web Function configuration (see `docs/constructs/web-function.md`)

**Extensions** (`src/LayeredCraft.Cdk.Constructs/Extensions/`)
- `StackExtensions`: Utility methods for CDK Stack operations
- `CreateExportName`: Generates consistent CloudFormation export names with hash truncation support

### Key Design Patterns

1. **Construct Pattern**: Uses AWS CDK construct pattern for reusable infrastructure components
2. **Interface + Record Pattern**: Props classes use both interface and record for flexibility and immutability
3. **Least-Privilege Permissions**: Invocation permissions go on the alias by default; function and version targets are opt-in
4. **OpenTelemetry Integration**: Configurable support for AWS OTEL collector layer with version and architecture options
5. **Versioning Strategy**: Creates new versions on every deployment with a configurable alias (default "live")

### Target Frameworks
- .NET 10 and .NET 11
- Uses AWS CDK v2 (Amazon.CDK.Lib 2.279.0 minimum; the Web Function constructs are built on the native L2 and require its OAC signing enum values)
- SDK pinned by `global.json` (11.0.100, `rollForward: latestFeature`)

### OpenTelemetry Configuration (v2.0.0+)
Starting with version 2.0.0, the OpenTelemetry layer configuration has been updated:

- **Default Behavior**: OTEL layer is now **disabled by default** (breaking change from v1.x)
- **Architecture Support**: Configurable architecture via `Architecture` property (default: "amd64")
- **Version Control**: Configurable OTEL layer version via `OtelLayerVersion` property (default: "0-117-0")
- **Layer ARN Format**: `arn:aws:lambda:{region}:901920570463:layer:aws-otel-collector-{architecture}-ver-{version}:1`

To enable OTEL layer in v2.0.0+:
```csharp
var props = new LambdaFunctionConstructProps
{
    // ... other properties
    IncludeOtelLayer = true,           // Explicitly enable
    Architecture = "arm64",            // Optional: change architecture
    OtelLayerVersion = "0-117-0"       // Optional: specify version
};
```

## Testing Framework

### Test Structure
- xUnit v3 on Microsoft.Testing.Platform (`xunit.v3.mtp-v2`; `global.json` selects the MTP runner). There is no VSTest adapter (`Microsoft.NET.Test.Sdk` and `xunit.runner.visualstudio` were removed in 3.0.0).
- Compono (`Compono`, `Compono.XunitV3`) for test composition; no AutoFixture and no NSubstitute
- AwesomeAssertions for fluent assertions
- AWS CDK Template assertions for infrastructure testing

### Test Architecture
**Composition profiles** (`TestKit/Profiles/`), one `ICompositionProfile` per construct's props, used with `[Compose<TProfile>]` or `[Compose<TProfile, TConfig>]`:
- `LambdaFunctionConstructPropsProfile` + `LambdaFunctionConstructPropsConfig(LambdaFunctionConstructPropsOptions)` (`[Flags]`: `OtelLayer`, `Permissions`, `FunctionUrl`)
- `StaticSiteConstructPropsProfile` + `StaticSiteConstructPropsConfig(StaticSiteConstructPropsOptions)` (`ApiDomain`, `AlternateDomains`)
- `CognitoUserPoolConstructPropsProfile` + its config (branding on/off)
- `DynamoDbTableConstructPropsProfile`, `WebFunctionConstructPropsProfile` (no per-test configuration)

Example:
```csharp
[Theory]
[Compose<LambdaFunctionConstructPropsProfile, LambdaFunctionConstructPropsConfig>(LambdaFunctionConstructPropsOptions.Permissions)]
public void Construct_ShouldCreateLambdaFunction(LambdaFunctionConstructProps props) { ... }
```

### Test Data Strategy
- Behavior-defining values (resource names, domains, asset paths) are visible literals in the profiles. Incidental values (for example Lambda memory and timeout, Web Function log levels) are generated deterministically from the composition context, within valid AWS ranges.
- The props members are optional (non-`required`), which Compono's generated plans do not populate, so each profile registers a factory; the reason is documented in each profile.
- Load the Compono consumer skill before changing these tests; never reintroduce AutoFixture or reflection-based workarounds.
- Test assets include `test-lambda.zip` for Lambda deployment packages and `static-site/` folder for static site assets

### Testing Helpers (`src/LayeredCraft.Cdk.Constructs/Testing/`)
The library includes comprehensive testing helpers for consumers:

**CdkTestHelper** (`CdkTestHelper.cs`):
- `CreateTestStack()`: Creates CDK app and stack with test environment
- `CreateTestStack<TStack>()`: Creates custom stack types directly using generics and reflection
- `CreateTestStackMinimal()`: Creates only the stack (app created internally)  
- `CreateTestStackMinimal<TStack>()`: Creates custom stack types with app created internally
- `GetTestAssetPath()`: Resolves test asset paths relative to executing assembly
- `CreatePropsBuilder()`: Creates fluent builder with Lambda test defaults
- `CreateStaticSitePropsBuilder()`: Creates fluent builder with static site test defaults
- `CreateDynamoDbTablePropsBuilder()`: Creates fluent builder with DynamoDB table test defaults
- `CreateWebFunctionPropsBuilder()`: Creates fluent builder with Web Function test defaults (choose the auth mode explicitly)

**LambdaFunctionConstructAssertions** (`LambdaFunctionConstructAssertions.cs`):
- Extension methods for Template assertions
- `ShouldHaveLambdaFunction()`, `ShouldHaveOtelLayer()`, `ShouldHaveCloudWatchLogsPermissions()`, `ShouldHaveSnapStart()`, etc.

**LambdaFunctionConstructPropsBuilder** (`LambdaFunctionConstructPropsBuilder.cs`):
- Fluent builder for creating test props with common AWS service integrations
- Methods like `WithDynamoDbAccess()`, `WithS3Access()`, `WithApiGatewayPermission()`, `WithSnapStart()`

**StaticSiteConstructAssertions** (`StaticSiteConstructAssertions.cs`):
- Extension methods for Template assertions specific to static sites
- `ShouldHaveCompleteStaticSite()`, `ShouldHaveStaticWebsiteBucket()`, `ShouldHaveCloudFrontDistribution()`, `ShouldHaveSSLCertificate()`, `ShouldHaveRoute53Records()`, `ShouldHaveApiProxyBehavior()`, etc.

**StaticSiteConstructPropsBuilder** (`StaticSiteConstructPropsBuilder.cs`):
- Fluent builder for creating static site test props with scenario-based configurations
- Methods like `WithDomainName()`, `WithAlternateDomains()`, `WithApiDomain()`, `ForBlog()`, `ForDocumentation()`, `ForSinglePageApp()`

**PrivateStaticAssetsConstructAssertions** / **PrivateStaticAssetsConstructPropsBuilder**:
- `ShouldHavePrivateBucket()`, `ShouldNotHaveWebsiteEndpoint()`, `ShouldHaveOacOnlyOrigin()`, `ShouldScopeBucketPolicyToDistribution()`, `ShouldHaveHttpsOnlyViewerPolicy()`, `ShouldHaveBucketDeployment()`, `ShouldHaveDnsRecords()`
- Builder methods such as `WithDestinationKeyPrefix()`, `WithCacheControl()`, `WithDomain()`, `WithSpaRouting()`

**DynamoDbTableConstructAssertions** (`DynamoDbTableConstructAssertions.cs`):
- Extension methods for Template assertions specific to DynamoDB tables
- `ShouldHaveDynamoTable()`, `ShouldHavePartitionKey()`, `ShouldHaveSortKey()`, `ShouldHaveGlobalSecondaryIndex()`, `ShouldHaveTableStream()`, `ShouldHaveTimeToLiveAttribute()`, `ShouldHaveTableOutputs()`, etc.

**DynamoDbTableConstructPropsBuilder** (`DynamoDbTableConstructPropsBuilder.cs`):
- Fluent builder for creating DynamoDB table test props with scenario-based configurations
- Methods like `WithTableName()`, `WithPartitionKey()`, `WithSortKey()`, `WithGlobalSecondaryIndex()`, `WithStream()`, `WithTimeToLiveAttribute()`, `ForUserTable()`, `ForSessionTable()`, `ForEventSourcing()`

**WebFunctionConstructAssertions** (`WebFunctionConstructAssertions.cs`):
- Extension methods for `Template` assertions specific to Web Functions
- `ShouldHaveWebFunction()`, `ShouldHaveRevision()`, `ShouldHaveRevisionCode()`, `ShouldHaveEndpoint()`, `ShouldHaveEndpointScaling()`, `ShouldHaveInvokeGrant()`, `ShouldHaveSingleResourcePolicy()`, `ShouldHaveNoResourcePolicy()`, `ShouldAllowCloudFront()`, `ShouldAllowResourcePolicyPrincipal()`, `ShouldHaveWebFunctionOac()`, `ShouldHaveCodeBucketReadStatement()`, `ShouldHaveWebFunctionLogGroup()`, `ShouldHaveCompanionLogGroup()`, `ShouldHaveRevisionDependingOnLogGroups()`
- Match by function and endpoint **names**, not logical IDs; require `Effect = Allow` with the expected action and endpoint resource. Log-group assertions match by log-group name and exact `RetentionInDays`; use `ShouldHaveWebFunctionLogGroup`, not the Lambda construct's `ShouldHaveLogGroup`

**WebFunctionConstructPropsBuilder** (`WebFunctionConstructPropsBuilder.cs`):
- Fluent builder for Web Function props: `WithFunctionName()`, `WithCode()`, `WithTestArtifact()`, `WithIamAuthEndpoint()`, `WithApplicationManagedEndpoint()`, `WithEndpoint()`, `WithEnvironmentVariable()`, `WithEntryPoint()`, `WithTimeout()`, `WithMaxConcurrencyPerEnvironment()`, `WithRole()`, `WithLogs()`, `Build()`
- `Build()` throws without code or an endpoint; the builder never selects an auth mode

**Golden Templates** (`test/LayeredCraft.Cdk.Constructs.Tests/GoldenTemplates/`):
- Full synthesized templates pinned for every construct via `GoldenTemplate.AssertMatches(stack, "<file>.json")`
- Existing-construct goldens must show **zero diff** on any dependency or `Amazon.CDK.Lib` bump
- Regenerate intentionally with `UPDATE_GOLDEN_TEMPLATES=1` (the harness rewrites the checked-in file and fails once so the change is reviewed)

**Critical Testing Pattern**: 
- Always create CDK templates AFTER adding constructs to stacks
- Use `Template.FromStack(stack)` after construct creation, not before

**Generic Stack Creation**:
- Use `CreateTestStack<TStack>()` and `CreateTestStackMinimal<TStack>()` for custom stack types
- Use `CreateTestStack<TStack, TProps>()` and `CreateTestStackMinimal<TStack, TProps>()` for custom props types
- These methods use `Activator.CreateInstance` with `BindingFlags.NonPublic` to support internal constructors
- Eliminates the need to create unused base stacks when testing custom stack implementations
- Supports any stack type that inherits from `Amazon.CDK.Stack` and follows the standard constructor pattern
- **Constructor Support**: Works with both public and internal constructors (CDK default is internal)
- **Dual Generics**: Use dual generics when your stack constructor expects specific props interfaces

## Development Practices

### Code Style
- `LangVersion` default: the C# version the SDK selects for each target framework (records, required properties, collection expressions)
- Nullable reference types enabled
- Implicit usings enabled
- Uses `required` properties for mandatory configuration

### NuGet Package Configuration
- Configured for NuGet.org publishing with MIT license
- Includes source linking via Microsoft.SourceLink.GitHub
- Symbol packages (snupkg) enabled for debugging support
- Package metadata includes proper tagging for discoverability

### AWS CDK Patterns
- Uses `PROVIDED_AL2023` runtime for Lambda functions (supports custom runtimes)
- Configurable OpenTelemetry layer version and architecture (defaults to version 0-117-0, amd64 architecture)
- Default memory: 1024MB, timeout: 6 seconds, log retention: 2 weeks
- Uses `RemovalPolicy.RETAIN` for Lambda versions to prevent deletion

### CDK Upgrade Regression Rule
- The Web Function constructs classify IAM principals and decide whether to write an identity policy partly from the concrete .NET types jsii materializes (exported `Role`/`User`/`Group`/`LazyRole`/`PrincipalWithConditions`) versus interface proxies for CDK-private classes (immutable/imported roles). A `Amazon.CDK.Lib` upgrade can silently change that materialization and therefore the authorization outcome.
- Every `Amazon.CDK.Lib` upgrade — including Dependabot bumps — MUST run the focused real-CDK Web Function security tests, especially the `CdkUpgradeGuard_*` suite in `WebFunctionSecurityTests.cs`, before the upgrade is accepted. A failure blocks the upgrade until the behavior is re-verified.
- Authorization-behavior changes surface as an assertion mismatch on the expected policy direction (identity policy vs. resource policy vs. thrown error), not as a compile error. Review the `CdkUpgradeGuard_*` failures first when a CDK bump changes IAM output; the library fails closed when authorization cannot be established.

## Testing Patterns

### CDK Infrastructure Testing

The package provides comprehensive testing helpers with support for:
- **Custom stack types** with public or internal constructors
- **Custom props interfaces** that extend IStackProps
- **Automatic test asset** path resolution
- **Fluent assertion methods** for common AWS resources

**CRITICAL: Test Collection Requirement**
- All CDK construct tests MUST be decorated with `[Collection("CDK Tests")]` to ensure sequential execution
- CDK tests cannot run in parallel due to shared CDK context and resource conflicts
- This is already configured in the existing test files and must be maintained for all new construct tests

```csharp
[Collection("CDK Tests")]
public class LambdaFunctionConstructTests
{
    // Your CDK construct tests here
}
```

### Generic Stack Creation Methods

**Single Generic (for IStackProps):**
```csharp
// Works with both public and internal constructors
var (app, stack) = CdkTestHelper.CreateTestStack<MyStack>("stack-name", stackProps);
var stack = CdkTestHelper.CreateTestStackMinimal<MyStack>("stack-name", stackProps);
```

**Dual Generic (for custom props interfaces):**
```csharp
// Exact type matching for Activator.CreateInstance
var (app, stack) = CdkTestHelper.CreateTestStack<MyStack, IMyProps>("stack-name", customProps);
var stack = CdkTestHelper.CreateTestStackMinimal<MyStack, IMyProps>("stack-name", customProps);
```

**Important Implementation Notes:**
- Methods use `BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic` to access internal constructors
- This follows standard testing library patterns for accessing non-public members
- CDK's default pattern is internal constructors, so this support is essential for real-world testing
- The reflection approach ensures compatibility with any custom stack implementation
## Issue Tracking (Beads)

This repository tracks execution state in [Beads](https://github.com/steveyegge/beads) (`bd`, prefix `cdkc`). GitHub issues hold scope and acceptance criteria; Beads hold claims, subtasks, dependencies, gates, notes and evidence.

**Storage and synchronization (owner decision, 2026-11-24).** Beads records live in an embedded Dolt database (`.beads/embeddeddolt/`, `dolt_database: cdkc`) and are synchronized through Dolt refs in this GitHub repository, the same model as the owner's Jedi Duel repository:

- `refs/dolt/data` holds the Dolt database history, outside normal branches.
- `__dolt_remote_info__` is a Beads-managed branch recording Dolt remote metadata.

Both are required for synchronization. Do not delete, rename, force-update or merge them, and do not open PRs from `__dolt_remote_info__`.

- Synchronize with `bd dolt pull` before writing and `bd dolt push` after writing. Never `bd dolt push --force`, and never resolve conflicts with `--strategy ours|theirs`, without the owner's approval.
- `.beads/issues.jsonl` is **not** tracked: JSONL exports are local interchange files only (ignored by `.beads/.gitignore`). Never commit a Beads export in a PR.
- Committed Beads files: `.beads/.gitignore`, `.beads/README.md`, `.beads/config.yaml`, `.beads/metadata.json`. The database, backups, locks and runtime state are local.
- Bead text syncs to GitHub: never put secrets, credentials or personal data in titles, descriptions or notes.

**Fresh clone or new machine:**

```bash
git clone git@github.com:LayeredCraft/cdk-constructs.git && cd cdk-constructs
cat .beads/metadata.json              # must show "dolt_database": "cdkc"; otherwise stop
git ls-remote origin 'refs/dolt/*'    # must show refs/dolt/data
chmod 700 .beads
git config beads.role maintainer
bd bootstrap --dry-run                # expect "Bootstrap plan: clone from remote", Database: cdkc
bd bootstrap --yes
bd list --all                         # compare with another working copy
```

Never run `bd init` in a clone of this repository. Linked Git worktrees share the primary checkout's database.

**Agents.** The orchestrating agent is the only Beads actor. Delegated implementation workers never create, modify or synchronize Beads and never edit `.beads/`.
