using Amazon.CDK;
using Constructs;

namespace LayeredCraft.Cdk.Constructs;

/// <summary>
/// Reserves the CloudFormation logical id a resource would have had under the pre-L2 (L1) construct tree, so a
/// resource that the native <c>Amazon.CDK.AWS.Lambda.WebFunction</c> L2 creates at a different construct path can
/// keep the id existing deployments already use.
/// </summary>
/// <remarks>
/// The native L2 creates its function, revision, endpoint and resource policy one level below the path this
/// library's construct occupies, which changes every generated logical id. A resource that changes its logical id
/// is replaced by CloudFormation, so the ids are part of the deployment contract. This helper allocates the id for
/// the legacy path and then detaches the throwaway element that reserved it.
/// </remarks>
internal static class WebFunctionLogicalIds
{
    /// <summary>
    /// Allocates and returns the logical id an <see cref="CfnResource"/> at
    /// <paramref name="parent"/>.<paramref name="childId"/> would receive, without leaving a resource behind.
    /// </summary>
    /// <param name="parent">The construct the legacy resource was a child of.</param>
    /// <param name="childId">The legacy child id.</param>
    /// <returns>The legacy logical id.</returns>
    internal static string Reserve(Construct parent, string childId)
    {
        var placeholder = new CfnResource(parent, childId, new CfnResourceProps
        {
            Type = "AWS::CloudFormation::WaitConditionHandle",
        });

        var logicalId = Stack.Of(parent).GetLogicalId(placeholder);
        parent.Node.TryRemoveChild(childId);
        return logicalId;
    }
}
