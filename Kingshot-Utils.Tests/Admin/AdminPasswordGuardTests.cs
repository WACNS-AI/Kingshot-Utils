using Kingshot_Utils.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kingshot_Utils.Tests.Admin;

public class AdminPasswordGuardTests
{
    private sealed class ListLogger : ILogger
    {
        public List<(LogLevel Level, string Text)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Entries.Add((logLevel, formatter(state, exception)));
    }

    [Theory]
    [InlineData("tiny9")]
    [InlineData("123456789")]
    [InlineData("change-me-admin")]
    [InlineData("change-me-but-very-long-indeed")]
    public void Outside_development_a_weak_initial_password_refuses_to_start(string password)
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            AdminPasswordGuard.Check(password, isDevelopment: false, NullLogger.Instance)
        );
        Assert.Contains("Admin:InitialPassword", ex.Message);
        Assert.Contains("10", ex.Message);
        Assert.DoesNotContain(password, ex.Message); // never echo the secret
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a-long-owner-password")]
    [InlineData("0123456789")]
    public void Outside_development_an_unset_or_strong_password_is_accepted(string? password)
    {
        AdminPasswordGuard.Check(password, isDevelopment: false, NullLogger.Instance);
    }

    [Fact]
    public void In_development_a_weak_password_only_logs_a_warning()
    {
        var log = new ListLogger();
        AdminPasswordGuard.Check("change-me-admin", isDevelopment: true, log);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.DoesNotContain("change-me-admin", entry.Text);
    }

    [Fact]
    public void In_development_a_strong_password_logs_nothing()
    {
        var log = new ListLogger();
        AdminPasswordGuard.Check("a-long-owner-password", isDevelopment: true, log);
        Assert.Empty(log.Entries);
    }

    [Fact]
    public void Production_host_with_placeholder_password_fails_to_start()
    {
        using var f = new SiteFactory().WithConfig("Admin:InitialPassword", "change-me-admin");
        using var prod = f.WithWebHostBuilder(b => b.UseEnvironment("Production"));
        var ex = Assert.ThrowsAny<Exception>(() => prod.CreateClient());
        var guard = Assert.IsType<InvalidOperationException>(ex.GetBaseException());
        Assert.StartsWith("Admin:InitialPassword", guard.Message);
    }
}
