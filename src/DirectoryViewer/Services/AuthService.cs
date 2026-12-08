using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;

namespace DirectoryViewer.Services;

public sealed class AuthService
{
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

    public async Task<AuthenticationResult> AcquireTokenAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var accounts = await _app.GetAccountsAsync().ConfigureAwait(false);
            var account = accounts.FirstOrDefault() ?? PublicClientApplication.OperatingSystemAccount;

            return await _app
                .AcquireTokenSilent(Scopes, account)
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MsalUiRequiredException)
        {
            return await _app
                .AcquireTokenInteractive(Scopes)
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
