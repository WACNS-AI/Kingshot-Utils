using System.Xml.Linq;
using Kingshot_Utils.Secrets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Data;

/// <summary>
/// Stores the ASP.NET Core Data Protection key ring in the <c>data_protection_keys</c> table, so the owner cookie and
/// antiforgery tokens survive restarts and recreated containers. Keys are rare (one every 90 days), so the synchronous
/// <see cref="IXmlRepository"/> contract simply waits on the async database calls.
/// </summary>
public sealed class MySqlXmlRepository(IMySqlDb db) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements() =>
        db.QueryAsync<string>("SELECT xml FROM data_protection_keys ORDER BY id")
            .GetAwaiter()
            .GetResult()
            .Select(x => XElement.Parse(x))
            .ToList();

    public void StoreElement(XElement element, string friendlyName) =>
        db.ExecuteAsync(
                "INSERT INTO data_protection_keys (friendly_name, xml, created_utc) VALUES (@friendlyName, @xml, @now)",
                new
                {
                    friendlyName,
                    xml = element.ToString(SaveOptions.DisableFormatting),
                    now = DateTime.UtcNow,
                }
            )
            .GetAwaiter()
            .GetResult();
}

public static class DataProtectionServiceCollectionExtensions
{
    public const string ApplicationName = "KingshotUtils";

    /// <summary>Data Protection with a fixed application name and the key ring in MySQL (needs <see cref="IMySqlDb"/>).</summary>
    public static IServiceCollection AddMySqlDataProtection(this IServiceCollection services)
    {
        services.AddDataProtection().SetApplicationName(ApplicationName);
        services
            .AddOptions<KeyManagementOptions>()
            .Configure<IMySqlDb, MasterKey>(
                (o, db, masterKey) =>
                {
                    o.XmlRepository = new MySqlXmlRepository(db);
                    o.XmlEncryptor = new MasterKeyXmlEncryptor(masterKey); // the ring is useless without Secrets:MasterKey
                }
            );
        services.TryAddSingleton<ISecretProtector, SecretProtector>();
        return services;
    }
}
