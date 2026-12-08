using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Access.Preview;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Tests.Access;

/// <summary>The preview path of <see cref="RequireFeatureFilter"/> and <see cref="PreviewStoredOnlyResultFilter"/>, with no host and no database.</summary>
public class PreviewFilterTests
{
    private sealed class FakeAccess(FeatureGate gate) : IAccessService
    {
        public Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default) => Task.FromResult(gate);

        public Task<bool> CanAsync(string featureKey, CancellationToken ct = default) => Task.FromResult(gate is FeatureGate.Allowed);
    }

    private sealed class FakeSettings(bool indexable = false, int maxVerdicts = 3) : ISettings
    {
        public T Current<T>(SettingKey<T> key) =>
            (T)(object)(key.Key == PreviewSettings.Indexable.Key ? indexable : key.Key == PreviewSettings.MaxVerdicts.Key ? maxVerdicts : throw new KeyNotFoundException(key.Key));

        public Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken ct = default) => Task.FromResult(Current(key));

        public Task<SettingResult> SetAsync(string key, string json, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task ResetAsync(string key, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<SettingState>> ListAsync(string? group, string? query, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class KeyLocalizer : IStringLocalizer<SharedResource>
    {
        public LocalizedString this[string name] => new(name, name);

        public LocalizedString this[string name, params object[] arguments] => new(name, name);

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    private sealed record Outcome(ActionExecutingContext Context, bool NextRan, bool? StoredOnlyInNext);

    private static async Task<Outcome> RunAsync(FeatureGate gate, string? previewableKey, bool indexable = false)
    {
        var http = new DefaultHttpContext();
        var descriptor = new ActionDescriptor { EndpointMetadata = previewableKey is null ? [] : [new PreviewableAttribute(previewableKey)] };
        var context = new ActionExecutingContext(
            new ActionContext(http, new RouteData(), descriptor),
            [],
            new Dictionary<string, object?>(),
            new object()
        );
        var filter = new RequireFeatureFilter("player.lookup", new FakeAccess(gate), new EmptyModelMetadataProvider(), new FakeSettings(indexable));
        var ran = false;
        bool? stored = null;
        await filter.OnActionExecutionAsync(
            context,
            () =>
            {
                ran = true;
                stored = StoredOnly.Now;
                return Task.FromResult(new ActionExecutedContext(context, [], new object()));
            }
        );
        return new Outcome(context, ran, stored);
    }

    [Fact]
    public async Task A_previewable_action_runs_stored_only_with_preview_mode_and_noindex()
    {
        var o = await RunAsync(new FeatureGate.Preview(), "player.lookup");

        Assert.True(o.NextRan);
        Assert.True(o.StoredOnlyInNext);
        Assert.False(StoredOnly.Now); // the scope ended with the action
        Assert.True(PreviewMode.IsOn(o.Context.HttpContext));
        Assert.Equal("noindex", o.Context.HttpContext.Response.Headers["X-Robots-Tag"].ToString());
        Assert.Null(o.Context.Result);
    }

    [Fact]
    public async Task The_indexable_setting_drops_the_noindex_header()
    {
        var o = await RunAsync(new FeatureGate.Preview(), "player.lookup", indexable: true);

        Assert.True(o.NextRan);
        Assert.False(o.Context.HttpContext.Response.Headers.ContainsKey("X-Robots-Tag"));
    }

    [Fact]
    public async Task An_action_that_is_not_previewable_gets_the_sign_in_notice_and_never_runs()
    {
        var o = await RunAsync(new FeatureGate.Preview(), previewableKey: null);

        Assert.False(o.NextRan);
        Assert.False(PreviewMode.IsOn(o.Context.HttpContext));
        var view = Assert.IsType<ViewResult>(o.Context.Result);
        Assert.Equal("FeatureGatePage", view.ViewName);
        Assert.IsType<FeatureGate.NeedsSignIn>(view.ViewData.Model);
    }

    [Fact]
    public async Task An_action_previewable_for_another_key_is_not_a_preview_here()
    {
        var o = await RunAsync(new FeatureGate.Preview(), "kvk.matchups");

        Assert.False(o.NextRan);
        Assert.IsType<ViewResult>(o.Context.Result);
    }

    [Fact]
    public async Task A_visitor_who_is_allowed_gets_the_full_action_not_a_preview()
    {
        var o = await RunAsync(new FeatureGate.Allowed(), "player.lookup");

        Assert.True(o.NextRan);
        Assert.False(o.StoredOnlyInNext);
        Assert.False(PreviewMode.IsOn(o.Context.HttpContext));
    }

    [Fact]
    public async Task The_result_filter_keeps_view_rendering_stored_only_for_a_preview_only()
    {
        var filter = new PreviewStoredOnlyResultFilter();
        foreach (var on in new[] { true, false })
        {
            var http = new DefaultHttpContext();
            if (on)
                http.Items[PreviewMode.Key] = "player.lookup";
            var ctx = new ResultExecutingContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), [], new EmptyResult(), new object());
            bool? during = null;
            await filter.OnResultExecutionAsync(
                ctx,
                () =>
                {
                    during = StoredOnly.Now;
                    return Task.FromResult(new ResultExecutedContext(ctx, [], ctx.Result, new object()));
                }
            );
            Assert.Equal(on, during);
            Assert.False(StoredOnly.Now);
        }
    }

    [Fact]
    public void Verdict_lines_are_capped_by_the_setting_and_blank_lines_dropped()
    {
        var builder = new PreviewBuilder(new FakeSettings(maxVerdicts: 2), new KeyLocalizer());
        var content = builder.Build("Nova", null, null, PreviewBuilder.RosterPanel, ["a", " ", "b", "c"]);

        Assert.Equal(["a", "b"], content.VerdictLines);
        Assert.False(content.NotStored);
        Assert.True(builder.NotStored("Nova", PreviewBuilder.PlayerPanel).NotStored);
    }

    [Fact]
    public void Preview_is_a_catalog_level_only_on_previewable_keys()
    {
        Assert.True(FeatureCatalog.Find("player.lookup")!.Previewable);
        Assert.True(FeatureCatalog.Find("alliance.lookup")!.Previewable);
        Assert.True(FeatureCatalog.Find("kvk.matchups")!.Previewable);
        Assert.False(FeatureCatalog.Find("player.compare")!.Previewable);
    }
}
