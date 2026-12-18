using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;

namespace BorisPeople.Services;

public sealed class AuthService
{
    private static readonly NLog.Logger Log = NLog.LogManager.GetCurrentClassLogger();
    private static readonly string[] Scopes = ["User.Read.All"];
    private readonly IPublicClientApplication _app;

    public AuthService(string tenantId, string clientId, Func<nint> windowHandleProvider)
    {
        _app = PublicClientApplicationBuilder
            .Create(clientId)
            .WithAuthority(AzureCloudInstance.AzurePublic, tenantId)
            .WithParentActivityOrWindow(windowHandleProvider)
            .WithBroker(new BrokerOptions(BrokerOptions.OperatingSystems.Windows))
            .Build();
    }

    /// <summary>The signed-in account (e.g. someone@contoso.com) after the first token.</summary>
    public string? AccountUsername { get; private set; }

    public async Task<AuthenticationResult> AcquireTokenAsync(CancellationToken cancellationToken = default)
    {
        AuthenticationResult result;
        try
        {
            var accounts = await _app.GetAccountsAsync().ConfigureAwait(false);
            var account = accounts.FirstOrDefault() ?? PublicClientApplication.OperatingSystemAccount;

            result = await _app
                .AcquireTokenSilent(Scopes, account)
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MsalUiRequiredException ex)
        {
            Log.Info("Silent sign-in needs interaction ({ErrorCode}); prompting", ex.ErrorCode);
            result = await _app
                .AcquireTokenInteractive(Scopes)
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        AccountUsername = result.Account?.Username;
        return result;
    }

    /// <summary>
    /// A token for an optional extra permission (presence, out of office, time zone), without ever
    /// prompting. Null when it hasn't been granted (or anything else stops it), so the feature that
    /// needs it just doesn't show. Granting admin consent in the app registration makes it work on
    /// the next try.
    /// </summary>
    public async Task<string?> TryAcquireOptionalTokenAsync(string scope, CancellationToken cancellationToken = default)
    {
        try
        {
            var accounts = await _app.GetAccountsAsync().ConfigureAwait(false);
            var account = accounts.FirstOrDefault() ?? PublicClientApplication.OperatingSystemAccount;
            var result = await _app.AcquireTokenSilent(new[] { scope }, account).ExecuteAsync(cancellationToken).ConfigureAwait(false);
            return result.AccessToken;
        }
        catch (MsalException ex)
        {
            Log.Info("No token for optional permission {Scope} ({ErrorCode}); that feature stays hidden", scope, ex.ErrorCode);
            return null;
        }
    }
}
