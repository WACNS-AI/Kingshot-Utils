using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Settings;

public sealed record SiteSettingsChanged(SiteSettings Settings, DateTime OccurredUtc) : IDomainEvent;
