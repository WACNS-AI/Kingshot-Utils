using Kingshot_Utils.Data.Reset;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Search;

namespace Kingshot_Utils.Features.AdminData;

/// <summary>One data group on the page: its tables and how big they are (an estimate).</summary>
public sealed record ResetGroupRow(DataGroup Group, IReadOnlyList<string> Tables, long Rows, long Bytes);
