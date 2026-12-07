using Kingshot_Utils.Features.Access.Preview;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Kingshot_Utils.Features.Access;

/// <summary>
/// Gates an action behind a feature. Every gate that asks the visitor to do something (sign in, link, verify, hold a role or a plan)
/// renders <c>FeatureGatePage</c> (status 200); a hidden feature is a 404. A <see cref="FeatureGate.Preview"/> is shown as the sign-in
/// notice unless the action carries <see cref="PreviewableAttribute"/> for the same key: only then does it run, inside
/// <see cref="StoredOnly"/> and with <see cref="PreviewMode"/> on, so it can return its small preview. A key often gates a whole
/// controller, so no other action may run in full for a visitor who is only meant to get the preview.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequireFeatureAttribute : TypeFilterAttribute
{
    public RequireFeatureAttribute(string featureKey)
        : base(typeof(RequireFeatureFilter))
    {
        FeatureKey = featureKey;
        Arguments = [featureKey];
    }

    public string FeatureKey { get; }
}

public sealed class RequireFeatureFilter(string featureKey, IAccessService access, IModelMetadataProvider metadata, ISettings settings) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var gate = await access.GateAsync(featureKey, context.HttpContext.RequestAborted);
        switch (gate)
        {
            case FeatureGate.Allowed:
                await next();
                break;
            case FeatureGate.Hidden:
                context.Result = new NotFoundResult();
                break;
            case FeatureGate.Preview when IsPreviewable(context):
                PreviewMode.Turn(context.HttpContext, featureKey);
                if (!settings.Current(PreviewSettings.Indexable))
                    context.HttpContext.Response.Headers["X-Robots-Tag"] = "noindex";
                using (StoredOnly.Use())
                {
                    await next();
                }

                break;
            default:
                context.Result = new ViewResult
                {
                    ViewName = "FeatureGatePage",
                    StatusCode = StatusCodes.Status200OK,
                    ViewData = new ViewDataDictionary<FeatureGate>(metadata, context.ModelState) { Model = gate.AsNotice() },
                };
                break;
        }
    }

    private bool IsPreviewable(ActionExecutingContext context) =>
        context.ActionDescriptor.EndpointMetadata.OfType<PreviewableAttribute>().Any(a => string.Equals(a.FeatureKey, featureKey, StringComparison.Ordinal));
}
