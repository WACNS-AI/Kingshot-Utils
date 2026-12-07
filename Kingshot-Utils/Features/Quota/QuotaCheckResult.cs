using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Quota;

public static class QuotaCheckResult
{
    /// <summary>The page a guarded form post returns instead of saving: the quota check with a button that posts the same fields again, confirmed.</summary>
    public static ViewResult QuotaCheckPage(this Controller controller, QuotaCheck check, string cancelUrl)
    {
        controller.ViewData["CancelUrl"] = cancelUrl;
        return controller.View("QuotaCheckPage", check);
    }
}
