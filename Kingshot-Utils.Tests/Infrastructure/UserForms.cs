using Kingshot_Utils.Tests.Admin;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Posts a form of a public page the way a browser does: everything the page sends for it (its own antiforgery token, its
/// hidden fields, what is ticked and selected), then the changes the visitor typed on top. A renamed or dropped control fails
/// the test instead of saving nothing.
/// </summary>
internal static class UserForms
{
    public static Task<HttpResponseMessage> SubmitAsync(
        this RenderedForm form,
        UserSession visitor,
        IDictionary<string, string?>? changes = null,
        IEnumerable<KeyValuePair<string, string>>? pressed = null
    )
    {
        Assert.Equal("post", form.Method);
        Assert.True(form.HasAntiforgeryToken, $"form {form.Action} has no antiforgery token");
        var fields = form.Fields.ToList();
        foreach (var (name, value) in changes ?? new Dictionary<string, string?>())
        {
            Assert.True(form.Names.Contains(name), $"form {form.Action} has no control named {name}");
            fields.RemoveAll(p => p.Key == name);
            if (value is not null)
                fields.Add(new(name, value));
        }
        fields.AddRange(pressed ?? []);
        return visitor.PostPairsAsync(form.Action, fields);
    }
}
