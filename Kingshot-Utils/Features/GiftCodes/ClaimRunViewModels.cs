namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>A claim run as the page's script reads it while a run is going.</summary>
public sealed record ClaimRunStatusDto(string Status, string Stop, int Redeemed, int Already, int Attention, IReadOnlyList<ClaimRunCodeDto> Codes);

/// <param name="Result">Null while the code waits, then a redeem outcome name or <c>Skipped</c>.</param>
public sealed record ClaimRunCodeDto(string Code, string? Result);
