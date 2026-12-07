using Kingshot_Utils.Features.Events;

namespace Kingshot_Utils.Tests.Events;

/// <summary>A troop type the owner removed from the list stays valid for the entry that already holds it; new choices stay limited to the list.</summary>
public class SignupTroopAnswerTests
{
    private static readonly string[] Configured = ["infantry", "cavalry"];

    private static EventType Type() =>
        new(1, "t", new Dictionary<string, string>(), new Dictionary<string, string>(), true, 0, false, 0, 0, 0, 0, 0, 0, false, true, false, 6, false, 0, false, null);

    private static SignupInput Input(string? troop) => new(null, null, troop, null, null, null);

    [Fact]
    public void The_entrys_current_type_passes_after_it_left_the_list()
    {
        var answers = SignupService.Validate(Type(), Input("archer"), Configured, currentTroop: "archer");

        Assert.NotNull(answers);
        Assert.Equal("archer", answers.TroopType);
    }

    [Fact]
    public void A_new_choice_must_still_be_a_configured_type()
    {
        Assert.Null(SignupService.Validate(Type(), Input("archer"), Configured));
        Assert.Null(SignupService.Validate(Type(), Input("archer"), Configured, currentTroop: "siege"));
        Assert.Equal("cavalry", SignupService.Validate(Type(), Input("cavalry"), Configured, currentTroop: "archer")!.TroopType);
    }
}
