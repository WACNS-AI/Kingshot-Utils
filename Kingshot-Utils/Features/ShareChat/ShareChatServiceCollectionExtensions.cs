using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.ShareChat;

public static class ShareChatServiceCollectionExtensions
{
    /// <summary>"Copy for chat": the formatter's service, one source per kind, and the signed-in reader's saved format. Scoped, so a source may use scoped or singleton stores.</summary>
    public static IServiceCollection AddShareChat(this IServiceCollection services)
    {
        services.AddScoped<ChatShareService>();
        services.AddScoped<IChatShareSource, GiftCodesChatSource>();
        services.AddScoped<IChatShareSource, GiftCodeChatSource>();
        services.AddScoped<IChatShareSource, ScheduleItemChatSource>();
        services.AddScoped<IChatShareSource, ScheduleDayChatSource>();
        services.AddScoped<IChatShareSource, BearResultsChatSource>();
        services.AddScoped<IChatShareSource, LineupChatSource>();
        services.AddScoped<IChatFormatStore, ChatFormatStore>();
        return services;
    }
}
