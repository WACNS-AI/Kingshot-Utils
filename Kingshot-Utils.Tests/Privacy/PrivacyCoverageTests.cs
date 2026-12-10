using System.Reflection;
using Kingshot_Utils.Features.SitePages.Controllers;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.SitePages;

namespace Kingshot_Utils.Tests.Privacy;

/// <summary>
/// The facade is the only way a listing asks "may I show this player?". Every class marked <c>[ListsPlayers]</c> takes
/// <see cref="IPlayerPrivacy"/>; the classes that listed or saved players before the facade are all marked; and nothing else
/// reads the removal list directly.
/// </summary>
public sealed class PrivacyCoverageTests
{
    private static readonly Assembly App = typeof(IPlayerPrivacy).Assembly;

    private static IEnumerable<Type> Types => App.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false });

    private static bool Takes(Type type, Type parameter) =>
        type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Any(c => c.GetParameters().Any(p => p.ParameterType == parameter));

    /// <summary>The 15 classes that read the removal list before the facade existed, with the surface each one lists on.</summary>
    private static readonly (string Type, PrivacySurface[] Surfaces)[] Known =
    [
        ("Kingshot_Utils.Features.Kingdoms.Controllers.KingdomsController", [PrivacySurface.Board]),
        ("Kingshot_Utils.Features.Alliances.Controllers.AlliancesController", [PrivacySurface.Roster]),
        ("Kingshot_Utils.Features.Players.Controllers.PlayersController", [PrivacySurface.Profile, PrivacySurface.Compare]),
        ("Kingshot_Utils.Features.Advisor.Controllers.AdvisorController", [PrivacySurface.Profile]),
        ("Kingshot_Utils.Features.Refresh.Controllers.RefreshController", [PrivacySurface.Profile]),
        ("Kingshot_Utils.Features.Home.HomeService", [PrivacySurface.Profile]),
        ("Kingshot_Utils.Features.ShareCards.SearchShareCardSource", [PrivacySurface.ShareCard]),
        ("Kingshot_Utils.Search.SearchIndex", [PrivacySurface.Search, PrivacySurface.Suggest]),
        ("Kingshot_Utils.Features.Events.SignupService", [PrivacySurface.Signup]),
        ("Kingshot_Utils.Features.GiftCodes.Redeem.GiftCodePlayers", [PrivacySurface.Code]),
        ("Kingshot_Utils.Features.GiftCodes.Redeem.GiftRedeemService", [PrivacySurface.Code]),
        ("Kingshot_Utils.Features.BearHunt.BearHuntStore", [PrivacySurface.Board]),
        ("Kingshot_Utils.Features.History.WatchlistStore", [PrivacySurface.Target]),
        ("Kingshot_Utils.Features.History.SnapshotRecorder", [PrivacySurface.Profile]),
        ("Kingshot_Utils.MightPulse.Storage.StoredResourceStore", [PrivacySurface.Profile]),
    ];

    [Fact]
    public void Every_ListsPlayers_class_takes_the_privacy_facade()
    {
        var marked = Types.Where(t => t.GetCustomAttributes<ListsPlayersAttribute>().Any()).ToList();
        Assert.NotEmpty(marked);
        var missing = marked.Where(t => !Takes(t, typeof(IPlayerPrivacy))).Select(t => t.FullName).ToList();
        Assert.True(missing.Count == 0, "These list players but do not take IPlayerPrivacy: " + string.Join(", ", missing));
    }

    [Fact]
    public void The_known_listing_classes_carry_the_attribute_for_their_surface()
    {
        foreach (var (name, surfaces) in Known)
        {
            var type = App.GetType(name);
            Assert.True(type is not null, $"{name} no longer exists: update the list");
            var marked = type!.GetCustomAttributes<ListsPlayersAttribute>().Select(a => a.Surface).Order().ToArray();
            Assert.Equal(surfaces.Order().ToArray(), marked);
            Assert.True(Takes(type, typeof(IPlayerPrivacy)), $"{name} must take IPlayerPrivacy");
        }
    }

    [Fact]
    public void Only_the_removal_store_and_its_callers_in_the_privacy_area_touch_PlayerRemovals_directly()
    {
        string[] allowed =
        [
            typeof(PlayerPrivacy).FullName!,
            typeof(OptOutService).FullName!,
            typeof(RemovalReceiptSweep).FullName!, // clears contacts and old requests
            typeof(PrivacyController).FullName!, // files the request and reads its status
            "Kingshot_Utils.Features.AdminMembers.Controllers.AdminRemovalsController", // owner accept, reject, undo
        ];
        var offenders = Types
            .Where(t => Takes(t, typeof(PlayerRemovals)) && !allowed.Contains(t.FullName!))
            .Select(t => t.FullName)
            .ToList();
        Assert.True(offenders.Count == 0, "These read the removal list without the facade: " + string.Join(", ", offenders));
    }
}
