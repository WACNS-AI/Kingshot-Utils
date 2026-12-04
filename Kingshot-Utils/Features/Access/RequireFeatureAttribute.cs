using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Kingshot_Utils.Features.Access;

/// <summary>
/// Gates an action behind a feature. Sign-in and plan gates render <c>FeatureGatePage</c> (status 200); a hidden feature is a 404.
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

public sealed class RequireFeatureFilter(string featureKey, IAccessService access, IModelMetadataProvider metadata) : IAsyncActionFilter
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
            default:
                context.Result = new ViewResult
                {
                    ViewName = "FeatureGatePage",
                    StatusCode = StatusCodes.Status200OK,
                    ViewData = new ViewDataDictionary<FeatureGate>(metadata, context.ModelState) { Model = gate },
                };
                break;
        }
    }
}
