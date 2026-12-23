using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Amazon.CDK;
using Amazon.CDK.AWS.IAM;
using Amazon.CDK.AWS.Lambda;
using Amazon.CDK.AWS.Logs;
using Amazon.CDK.AWS.S3;
using Amazon.JSII.Runtime.Deputy;
using Constructs;
using LayeredCraft.Cdk.Constructs.Models;
// Amazon.CDK.Lib 2.278.0 adds same-named Web Function types to Amazon.CDK.AWS.Lambda;
// these aliases keep this library's own types unambiguous.
using IWebFunctionEndpointOptions = LayeredCraft.Cdk.Constructs.Models.IWebFunctionEndpointOptions;
using WebFunctionCodeConfig = LayeredCraft.Cdk.Constructs.Models.WebFunctionCodeConfig;
using WebFunctionEndpointType = LayeredCraft.Cdk.Constructs.Models.WebFunctionEndpointType;
using L2WebFunction = Amazon.CDK.AWS.Lambda.WebFunction;
using L2WebFunctionAuthType = Amazon.CDK.AWS.Lambda.WebFunctionAuthType;
using L2WebFunctionCode = Amazon.CDK.AWS.Lambda.WebFunctionCode;
using L2WebFunctionDefaultEndpointOptions = Amazon.CDK.AWS.Lambda.WebFunctionDefaultEndpointOptions;
using L2WebFunctionEndpointLocation = Amazon.CDK.AWS.Lambda.WebFunctionEndpointLocation;
using L2WebFunctionEndpointOptions = Amazon.CDK.AWS.Lambda.WebFunctionEndpointOptions;
using L2WebFunctionProps = Amazon.CDK.AWS.Lambda.WebFunctionProps;
using L2WebFunctionRuntime = Amazon.CDK.AWS.Lambda.WebFunctionRuntime;

namespace LayeredCraft.Cdk.Constructs;

/// <summary>
/// Creates an <c>AWS::Lambda::WebFunction</c>, its first revision, execution role, logging, and default endpoint.
/// Additional endpoints, resource-policy ownership, and invoke grants are added by later releases.
/// </summary>
/// <remarks>
/// This construct is built on the native <see cref="L2WebFunction"/> L2 in <c>Amazon.CDK.AWS.Lambda</c>. The L2
/// creates the function, revision and endpoint one construct level below this one, so each of their logical ids is
/// pinned back to the id the pre-L2 (L1) implementation generated (see <see cref="WebFunctionLogicalIds"/>). The
/// execution role, the two CloudWatch Logs groups, the single resource policy, the invoke grants, and the CloudFront
/// origin helpers stay owned by this construct because the L2 does not provide equivalent behaviour.
/// </remarks>
public sealed class WebFunctionConstruct : Construct, IGrantable
{
    private readonly L2WebFunction _function;
    private readonly List<WebFunctionEndpointConstruct> _endpoints = [];
    private readonly HashSet<string> _endpointNames = new(StringComparer.Ordinal);
    private readonly List<PolicyStatement> _resourcePolicyStatements = [];
    private Amazon.CDK.CfnResource? _resourcePolicyResource;
    private readonly string _companionRegion;
    private string? _centralizedLogGroupName;
    private bool _grantsCompanionWrite;
    private bool _hasNonHomeRegionEndpoint;
    private bool _companionCreateGroupGranted;

    private const string UnmanagedCompanionWarningId =
        "@layeredcraft/cdk-constructs:webFunctionUnmanagedCompanionLogGroup";

    /// <summary>Creates a Web Function.</summary>
    /// <param name="scope">The construct scope.</param>
    /// <param name="id">The construct id.</param>
    /// <param name="props">The Web Function configuration.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="props"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when a literal value is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a numeric literal is out of range.</exception>
    public WebFunctionConstruct(Construct scope, string id, IWebFunctionConstructProps props)
        : base(scope, id)
    {
        ArgumentNullException.ThrowIfNull(props);

        WebFunctionValidation.ValidateFunctionName(props.FunctionName);
        WebFunctionValidation.ValidateTimeout(props.Timeout);
        WebFunctionValidation.ValidateMaxConcurrencyPerEnvironment(props.MaxConcurrencyPerEnvironment);
        WebFunctionValidation.ValidateEnvironmentVariables(props.EnvironmentVariables);
        WebFunctionValidation.ValidateEntryPoint(props.EntryPoint, props.EnvironmentVariables);
        ValidateEndpointOptions(props.Endpoint);

        FunctionName = props.FunctionName;

        Role = props.Role ?? CreateExecutionRole();
        Logs = props.Logs;
        _companionRegion = Lazy.UncachedString(
            new CompanionRegionProducer(this),
            new LazyStringValueOptions { DisplayHint = "companionLogGroupRegion" });

        var (logGroup, logGroupName, localLogGroup) = ResolveLogs(props);

        EmitUnmanagedCompanionWarning(props);

        var codeConfig = props.Code.Bind(this);

        var functionLogicalId = WebFunctionLogicalIds.Reserve(this, "Function");
        var revisionLogicalId = WebFunctionLogicalIds.Reserve(this, "Revision");

        _function = new L2WebFunction(this, "WebFunction", BuildFunctionProps(props, codeConfig, logGroup));
        Node.DefaultChild = _function.Resource;

        _function.Resource.OverrideLogicalId(functionLogicalId);
        _function.ResourceRevision.OverrideLogicalId(revisionLogicalId);
        _function.ResourceRevision.FunctionName = props.FunctionName;

        // The L2 always creates a log group when none is supplied. ServiceDefault means "let the service own both
        // groups", so an imported reference keeps the L2 from creating a resource and the revision's telemetry is
        // trimmed back to the service-default shape (no LogGroup; the levels only when the caller set them).
        if (props.Logs is WebFunctionLogsServiceDefault)
        {
            var hasLevels = props.ApplicationLogLevel.HasValue || props.SystemLogLevel.HasValue;
            _function.ResourceRevision.AddPropertyDeletionOverride(
                hasLevels
                    ? "ServiceConfig.TelemetryConfig.LoggingConfig.LogGroup"
                    : "ServiceConfig.TelemetryConfig");
        }

        if (Role.Node.DefaultChild is CfnResource roleCfn)
            _function.ResourceRevision.Node.AddDependency(roleCfn);
        if (logGroup is not null && ShouldDependOn(logGroup))
            _function.ResourceRevision.Node.AddDependency(logGroup);
        if (localLogGroup is not null && ShouldDependOn(localLogGroup))
            _function.ResourceRevision.Node.AddDependency(localLogGroup);
        if (codeConfig.PolicyDependable is not null)
            _function.ResourceRevision.Node.AddDependency(codeConfig.PolicyDependable);

        LogGroup = logGroup;
        LocalLogGroup = localLogGroup;

        _endpointNames.Add(props.Endpoint.EndpointName);
        DefaultEndpoint = CreateDefaultEndpoint(props.Endpoint);

        Endpoints = _endpoints.AsReadOnly();
    }

    /// <summary>
    /// The native AWS CDK L2 <c>WebFunction</c> this construct wraps. Exposed for escape hatches and for consumers
    /// that want to pass the function to other native CDK L2 constructs.
    /// </summary>
    public L2WebFunction Function => _function;

    /// <summary>The Web Function name.</summary>
    public string FunctionName { get; }

    /// <summary>The Web Function ARN.</summary>
    public string FunctionArn => _function.WebFunctionArn;

    /// <summary>The current revision id.</summary>
    public string RevisionId => _function.RevisionId;

    /// <summary>The current revision ARN.</summary>
    public string RevisionArn => _function.RevisionArn;

    /// <summary>The execution role, created or supplied.</summary>
    public IRole Role { get; }

    /// <inheritdoc />
    public IPrincipal GrantPrincipal => Role.GrantPrincipal;

    /// <summary>The log group, or null when logs use the service default.</summary>
    public ILogGroup? LogGroup { get; }

    /// <summary>
    /// The companion log group named <c>{LogGroup}.local</c> that Lambda writes to in the stack Region, or
    /// null when this construct does not manage it. It is created by <see cref="WebFunctionLogs.Create"/> and
    /// supplied by <see cref="WebFunctionLogs.Use"/> when a companion is passed; it is null for
    /// <see cref="WebFunctionLogs.Use"/> without a companion and for <see cref="WebFunctionLogs.ServiceDefault"/>.
    /// </summary>
    public ILogGroup? LocalLogGroup { get; }

    /// <summary>The logging configuration chosen for this Web Function.</summary>
    internal WebFunctionLogs Logs { get; }

    /// <summary>The default endpoint.</summary>
    public WebFunctionEndpointConstruct DefaultEndpoint { get; }

    /// <summary>All endpoints owned by this Web Function, starting with <see cref="DefaultEndpoint"/>.</summary>
    public IReadOnlyList<WebFunctionEndpointConstruct> Endpoints { get; }

    /// <summary>
    /// Adds an endpoint. Every endpoint routes 100% of traffic to the current revision.
    /// </summary>
    /// <param name="id">The construct id for the new endpoint.</param>
    /// <param name="options">The endpoint configuration. Its name must be unique within the function.</param>
    /// <returns>The created endpoint.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="id"/> or <paramref name="options"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Thrown when an endpoint with the same name already exists.</exception>
    public WebFunctionEndpointConstruct AddEndpoint(string id, IWebFunctionEndpointOptions options)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(options);

        WebFunctionValidation.ValidateEndpointChildId(id);
        ValidateEndpointOptions(options);

        if (!_endpointNames.Add(options.EndpointName))
        {
            throw new InvalidOperationException(
                $"An endpoint named '{options.EndpointName}' already exists on Web Function '{FunctionName}'.");
        }

        var l2Endpoint = _function.AddEndpoint(id, BuildEndpointOptions(options));
        var endpoint = new WebFunctionEndpointConstruct(this, id, this, options, l2Endpoint);
        _endpoints.Add(endpoint);
        RegisterNonHomeEndpoint(options);

        return endpoint;
    }

    private WebFunctionEndpointConstruct CreateDefaultEndpoint(IWebFunctionEndpointOptions options)
    {
        var endpoint = new WebFunctionEndpointConstruct(this, "DefaultEndpoint", this, options, _function.Endpoint);
        _endpoints.Add(endpoint);
        RegisterNonHomeEndpoint(options);
        return endpoint;
    }

    private void RegisterNonHomeEndpoint(IWebFunctionEndpointOptions options)
    {
        if (options.EndpointType is not (WebFunctionEndpointType.PerRegion or WebFunctionEndpointType.MultiRegion))
            return;

        _hasNonHomeRegionEndpoint = true;

        if (_grantsCompanionWrite && _centralizedLogGroupName is not null)
            GrantCompanionCreateGroup(_centralizedLogGroupName);
    }

    private void ValidateEndpointOptions(IWebFunctionEndpointOptions options)
    {
        WebFunctionValidation.ValidateEndpointName(options.EndpointName);
        WebFunctionValidation.ValidateRegions(options.EndpointType, options.Regions, Stack.Of(this).Region);
        WebFunctionValidation.ValidateMaxEnvironments(options.MaxEnvironments);
        WebFunctionValidation.ValidateRateLimit(options.RateLimit);
    }

    /// <summary>Adds a statement to the function's single resource policy, creating it on first use.</summary>
    internal CfnResource AddResourcePolicyStatement(PolicyStatement statement)
    {
        WebFunctionValidation.ValidateResourcePolicyStatement(statement);

        var stored = statement.Copy(null);
        stored.Freeze();

        var candidate = new PolicyDocument(new PolicyDocumentProps
        {
            Statements = [.. _resourcePolicyStatements, stored],
        });

        var errors = candidate.ValidateForResourcePolicy(null);
        if (errors.Length > 0)
        {
            throw new InvalidOperationException(
                $"The resource policy for Web Function '{Node.Path}' is invalid: {string.Join("; ", errors)}");
        }

        _resourcePolicyStatements.Add(stored);

        var result = _function.AddToResourcePolicy(stored);
        if (!result.StatementAdded)
        {
            throw new InvalidOperationException(
                $"The resource policy for Web Function '{Node.Path}' did not accept an invocation statement.");
        }

        if (result.PolicyDependable is CfnResource resourcePolicy && _resourcePolicyResource is null)
        {
            _resourcePolicyResource = resourcePolicy;
            resourcePolicy.OverrideLogicalId(WebFunctionLogicalIds.Reserve(this, "ResourcePolicy"));

            if (resourcePolicy is Amazon.CDK.AWS.Lambda.CfnResourcePolicy policy
                && policy.PolicyDocument is PolicyDocument liveDocument)
            {
                resourcePolicy.AddPropertyOverride(
                    "PolicyDocument",
                    new SidFreeResourcePolicyDocument(liveDocument));
            }
        }

        return _resourcePolicyResource
               ?? throw new InvalidOperationException(
                   $"The resource policy for Web Function '{Node.Path}' was not created.");
    }

    /// <summary>
    /// Renders the L2 resource-policy document without the generated numeric statement ids at resolution time.
    /// The L2 renders generated <c>Sid</c> values whose numbers depend on insertion order, so two orderings of the
    /// same grants would synthesize differently. Reading the live document at resolution time keeps statements
    /// added after this construct's first contribution, including by later aspects and directly through the exposed
    /// <see cref="Function"/>, in the synthesized policy.
    /// </summary>
    private sealed class SidFreeResourcePolicyDocument : PolicyDocument
    {
        private readonly PolicyDocument _document;

        internal SidFreeResourcePolicyDocument(PolicyDocument document)
            : base((IPolicyDocumentProps?)null)
            => _document = document;

        public override object Resolve(IResolveContext context)
            => PolicyDocument.FromJson(CopyWithoutSids(_document.ToJSON())).Resolve(context);

        private static object CopyWithoutSids(object document)
        {
            if (document is not IDictionary<string, object> map)
                return CopyValue(document);

            var copy = new Dictionary<string, object>(map.Count, StringComparer.Ordinal);
            foreach (var pair in map)
            {
                copy[pair.Key] = pair.Key == "Statement"
                    ? CopyStatements(pair.Value)
                    : CopyValue(pair.Value);
            }

            return copy;
        }

        private static object CopyStatements(object statements)
            => statements switch
            {
                IDictionary<string, object> single => CopyStatement(single),
                IEnumerable<object> list => list
                    .Select(item => item is IDictionary<string, object> map ? CopyStatement(map) : CopyValue(item))
                    .ToArray(),
                _ => CopyValue(statements),
            };

        private static Dictionary<string, object> CopyStatement(IDictionary<string, object> statement)
        {
            var copy = new Dictionary<string, object>(statement.Count, StringComparer.Ordinal);
            foreach (var pair in statement)
            {
                if (pair.Key == "Sid")
                    continue;

                copy[pair.Key] = CopyValue(pair.Value);
            }

            return copy;
        }

        private static object CopyValue(object value)
            => value switch
            {
                IDictionary<string, object> map => CopyMap(map),
                IEnumerable<object> list => list.Select(CopyValue).ToArray(),
                _ => value,
            };

        private static Dictionary<string, object> CopyMap(IDictionary<string, object> map)
        {
            var copy = new Dictionary<string, object>(map.Count, StringComparer.Ordinal);
            foreach (var pair in map)
                copy[pair.Key] = CopyValue(pair.Value);

            return copy;
        }
    }

    private IRole CreateExecutionRole()
    {
        var role = new Role(this, "ExecutionRole", new RoleProps
        {
            AssumedBy = new ServicePrincipal("lambda.amazonaws.com"),
        });
        role.AddManagedPolicy(ManagedPolicy.FromAwsManagedPolicyName("service-role/AWSLambdaBasicExecutionRole"));
        return role;
    }

    private L2WebFunctionProps BuildFunctionProps(
        IWebFunctionConstructProps props,
        WebFunctionCodeConfig codeConfig,
        ILogGroup? logGroup)
    {
        // The artifact is always bound through an imported reference so the L2 never adds its own bucket-policy
        // statement. Read access for an owned bucket is granted by WebFunctionCode.Bind, and an externally managed
        // or imported bucket must gain no statement at all (Sharedale owns its artifact bucket policy).
        var codeBucket = Bucket.FromBucketName(this, "CodeBucket", codeConfig.Bucket);

        return new L2WebFunctionProps
        {
            WebFunctionName = props.FunctionName,
            Code = L2WebFunctionCode.FromBucket(codeBucket, codeConfig.Key, codeConfig.VersionId),
            Runtime = L2WebFunctionRuntime.Of(props.Runtime.Name),
            DefaultEndpointAuth = MapAuthType(props.Endpoint.AuthType),
            DefaultEndpoint = BuildDefaultEndpointOptions(props.Endpoint),
            Role = Role,
            LogGroup = logGroup ?? ResolveServiceDefaultLogGroup(props),
            Timeout = props.Timeout,
            MaxConcurrencyPerEnvironment = props.MaxConcurrencyPerEnvironment,
            Environment = BuildUserEnvironmentVariables(props),
            EntryPoint = string.IsNullOrEmpty(props.EntryPoint) ? null : props.EntryPoint,
            ApplicationLogLevel = props.ApplicationLogLevel,
            SystemLogLevel = props.SystemLogLevel,
            RevisionDescription = props.Description,
        };
    }

    private ILogGroup ResolveServiceDefaultLogGroup(IWebFunctionConstructProps props)
        => Amazon.CDK.AWS.Logs.LogGroup.FromLogGroupName(
            this,
            "ServiceDefaultLogGroup",
            $"/aws/lambda/web/{props.FunctionName}");


    private static L2WebFunctionDefaultEndpointOptions BuildDefaultEndpointOptions(IWebFunctionEndpointOptions options)
        => new()
        {
            EndpointName = options.EndpointName,
            EndpointLocation = MapEndpointLocation(options.EndpointType, options.Regions),
            MaxEnvironments = options.MaxEnvironments,
            RateLimit = options.RateLimit,
            EndpointDescription = string.IsNullOrEmpty(options.Description) ? null : options.Description,
        };

    private static L2WebFunctionEndpointOptions BuildEndpointOptions(IWebFunctionEndpointOptions options)
        => new()
        {
            AuthType = MapAuthType(options.AuthType),
            EndpointName = options.EndpointName,
            EndpointLocation = MapEndpointLocation(options.EndpointType, options.Regions),
            MaxEnvironments = options.MaxEnvironments,
            RateLimit = options.RateLimit,
            EndpointDescription = string.IsNullOrEmpty(options.Description) ? null : options.Description,
        };

    private static L2WebFunctionAuthType MapAuthType(Models.WebFunctionAuthType authType)
        => authType == Models.WebFunctionAuthType.IamAuth
            ? L2WebFunctionAuthType.IAM_AUTH
            : L2WebFunctionAuthType.APPLICATION_MANAGED;

    private static L2WebFunctionEndpointLocation MapEndpointLocation(
        WebFunctionEndpointType endpointType,
        IReadOnlyList<string> regions)
        => endpointType switch
        {
            WebFunctionEndpointType.MultiRegion => L2WebFunctionEndpointLocation.MultiRegion([.. regions]),
            WebFunctionEndpointType.PerRegion => L2WebFunctionEndpointLocation.PerRegion([.. regions]),
            _ => L2WebFunctionEndpointLocation.HomeRegion(),
        };

    private (ILogGroup? LogGroup, string? LogGroupName, ILogGroup? LocalLogGroup) ResolveLogs(
        IWebFunctionConstructProps props)
    {
        switch (props.Logs)
        {
            case WebFunctionLogsCreate create:
                {
                    var centralizedName = $"/aws/lambda/web/{props.FunctionName}";

                    var group = new LogGroup(this, "LogGroup", new LogGroupProps
                    {
                        LogGroupName = centralizedName,
                        Retention = create.Retention,
                        RemovalPolicy = create.RemovalPolicy,
                    });

                    var companion = new LogGroup(this, "LocalLogGroup", new LogGroupProps
                    {
                        LogGroupName = $"{centralizedName}.local",
                        Retention = create.CompanionRetention,
                        RemovalPolicy = create.RemovalPolicy,
                    });

                    _centralizedLogGroupName = centralizedName;
                    return (group, group.LogGroupName, companion);
                }
            case WebFunctionLogsUse use:
                {
                    _centralizedLogGroupName = use.LogGroup.LogGroupName;

                    if (ShouldGrantWrite(use.LogGroup))
                    {
                        _grantsCompanionWrite = true;
                        use.LogGroup.GrantWrite(Role);
                        GrantCompanionWrite(use.LogGroup.LogGroupName);

                        if (use.Companion is null)
                            GrantCompanionCreateGroup(use.LogGroup.LogGroupName);
                    }

                    return (use.LogGroup, use.LogGroup.LogGroupName, use.Companion);
                }
            default:
                _centralizedLogGroupName = $"/aws/lambda/web/{props.FunctionName}";
                return (null, null, null);
        }
    }

    private bool ShouldDependOn(ILogGroup logGroup)
        => logGroup is Construct construct
           && construct.Node.DefaultChild is CfnResource
           && Stack.Of(construct) == Stack.Of(this);

    private void GrantCompanionWrite(string centralizedLogGroupName)
        => Grant.AddToPrincipal(new GrantOnPrincipalOptions
        {
            Grantee = Role,
            Actions = ["logs:CreateLogStream", "logs:PutLogEvents"],
            ResourceArns = [FormatCompanionArn(centralizedLogGroupName, ":log-stream:*")],
        });

    private void GrantCompanionCreateGroup(string centralizedLogGroupName)
    {
        if (_companionCreateGroupGranted)
            return;

        _companionCreateGroupGranted = true;

        Grant.AddToPrincipal(new GrantOnPrincipalOptions
        {
            Grantee = Role,
            Actions = ["logs:CreateLogGroup"],
            ResourceArns = [FormatCompanionArn(centralizedLogGroupName, string.Empty)],
        });
    }

    private string FormatCompanionArn(string centralizedLogGroupName, string suffix)
        => Stack.Of(this).FormatArn(new ArnComponents
        {
            Service = "logs",
            Region = _companionRegion,
            Resource = "log-group",
            ResourceName = $"{centralizedLogGroupName}.local{suffix}",
            ArnFormat = ArnFormat.COLON_RESOURCE_NAME,
        });

    private void EmitUnmanagedCompanionWarning(IWebFunctionConstructProps props)
    {
        if (props.Logs is not WebFunctionLogsUse { Companion: null })
            return;

        Annotations.Of(this).AddWarningV2(UnmanagedCompanionWarningId, BuildUnmanagedCompanionMessage());
    }

    private string BuildUnmanagedCompanionMessage()
    {
        if (Token.IsUnresolved(FunctionName)
            || _centralizedLogGroupName is null
            || Token.IsUnresolved(_centralizedLogGroupName))
        {
            return "This Web Function writes to a log group whose companion log group is not managed by this " +
                   "construct. Lambda creates it on first request with no expiry unless it already exists. Pass " +
                   "the companion to WebFunctionLogs.Use(logGroup, companion) or set its retention separately.";
        }

        return $"Web Function '{FunctionName}' writes to '{_centralizedLogGroupName}', but its companion log " +
               $"group '{_centralizedLogGroupName}.local' is not managed by this construct. Lambda creates it on " +
               "first request with no expiry unless it already exists. Pass the companion to " +
               "WebFunctionLogs.Use(logGroup, companion) or set its retention separately.";
    }

    internal string DescribeCompanionLogGroup()
        => _centralizedLogGroupName is not null && !Token.IsUnresolved(_centralizedLogGroupName)
            ? $"the companion log group '{_centralizedLogGroupName}.local'"
            : "a per-Region companion log group";

    private sealed class CompanionRegionProducer : DeputyBase, IStringProducer
    {
        private readonly WebFunctionConstruct _construct;

        internal CompanionRegionProducer(WebFunctionConstruct construct)
            : base(new DeputyProps(Array.Empty<object>()))
            => _construct = construct;

        public string Produce(IResolveContext context)
            => _construct._hasNonHomeRegionEndpoint ? "*" : Stack.Of(_construct).Region;
    }

    private static bool ShouldGrantWrite(ILogGroup logGroup)
    {
        var name = logGroup.LogGroupName;
        if (Token.IsUnresolved(name))
            return true;

        return !name.StartsWith("/aws/lambda/", StringComparison.Ordinal);
    }

    private static Dictionary<string, string>? BuildUserEnvironmentVariables(IWebFunctionConstructProps props)
    {
        if (props.EnvironmentVariables is null || props.EnvironmentVariables.Count == 0)
            return null;

        return new Dictionary<string, string>(props.EnvironmentVariables);
    }
}
