using System.Reflection;
using Kingshot_Utils.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Routing;

namespace Kingshot_Utils.Tests.Infrastructure
{
    /// <summary>A controller that lives outside Features, so it must use the default /Views locations.</summary>
    public sealed class NonFeatureProbeController : Controller;

    public class FeatureViewLocationExpanderTests
    {
        private static readonly string[] Defaults = ["/Views/{1}/{0}.cshtml", "/Views/Shared/{0}.cshtml"];

        private static ViewLocationExpanderContext ContextFor(Type controller)
        {
            var action = new ControllerActionDescriptor { ControllerTypeInfo = controller.GetTypeInfo() };
            var actionContext = new ActionContext(new DefaultHttpContext(), new RouteData(), action);
            return new ViewLocationExpanderContext(actionContext, "Index", "Probe", null, null, isMainPage: true)
            {
                Values = new Dictionary<string, string?>(),
            };
        }

        [Fact]
        public void A_feature_controller_looks_in_its_own_views_first()
        {
            var context = ContextFor(typeof(Kingshot_Utils.Features.Probe.Controllers.ProbeController));
            var expander = new FeatureViewLocationExpander();

            expander.PopulateValues(context);
            var locations = expander.ExpandViewLocations(context, Defaults).ToArray();

            Assert.Equal("Probe", context.Values["feature"]);
            Assert.Equal(
                ["/Features/Probe/Views/{1}/{0}.cshtml", "/Features/Probe/Views/Shared/{0}.cshtml", .. Defaults],
                locations
            );
        }

        [Fact]
        public void A_controller_outside_features_keeps_the_default_locations()
        {
            var context = ContextFor(typeof(NonFeatureProbeController));
            var expander = new FeatureViewLocationExpander();

            expander.PopulateValues(context);

            Assert.DoesNotContain("feature", context.Values.Keys);
            Assert.Equal(Defaults, expander.ExpandViewLocations(context, Defaults));
        }

        [Fact]
        public void Two_features_get_different_view_cache_keys()
        {
            var expander = new FeatureViewLocationExpander();
            var a = ContextFor(typeof(Kingshot_Utils.Features.Probe.Controllers.ProbeController));
            var b = ContextFor(typeof(Kingshot_Utils.Features.Probe2.Controllers.OtherProbeController));

            expander.PopulateValues(a);
            expander.PopulateValues(b);

            Assert.NotEqual(a.Values["feature"], b.Values["feature"]);
        }

        [Fact]
        public void The_features_folder_has_view_imports_and_view_start()
        {
            Assert.True(File.Exists(Path.Combine(RepoPaths.AppRoot(), "Features", "_ViewImports.cshtml")));
            Assert.True(File.Exists(Path.Combine(RepoPaths.AppRoot(), "Features", "_ViewStart.cshtml")));
        }

        [Fact]
        public void View_roots_start_with_views_and_every_view_file_is_found()
        {
            Assert.Equal(Path.Combine(RepoPaths.AppRoot(), "Views"), RepoPaths.ViewRoots()[0]);
            Assert.Contains(RepoPaths.ViewFiles(), f => f.EndsWith("_Layout.cshtml"));
        }
    }
}

namespace Kingshot_Utils.Features.Probe.Controllers
{
    public sealed class ProbeController : Controller;
}

namespace Kingshot_Utils.Features.Probe2.Controllers
{
    public sealed class OtherProbeController : Controller;
}
