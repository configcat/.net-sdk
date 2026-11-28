using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ConfigCat.Client;
using ConfigCat.Client.ConfigService;
using ConfigCat.Client.Configuration;
using ConfigCat.Client.Shims;
using ConfigCat.Extensions.Hosting.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ConfigCat.Extensions.Hosting;

internal sealed class ConfigCatInitializer : IConfigCatInitializer
{
    private readonly IServiceProvider serviceProvider;

    private readonly ConfigCatInitMode initMode;

    public ConfigCatInitializer(IOptions<ConfigCatInitializerOptions> options, IServiceProvider serviceProvider)
    {
        this.serviceProvider = serviceProvider;

        var opts = options.Value;
        this.initMode = opts.InitMode;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var logger = this.serviceProvider.GetService<ILogger<ConfigCatInitializer>>();

        var keyedServiceProvider = this.serviceProvider as IKeyedServiceProvider;

        static IKeyedServiceProvider EnsureKeyedServiceProvider(IKeyedServiceProvider? keyedServiceProvider, IServiceProvider serviceProvider)
        {
            return keyedServiceProvider
                ?? throw new InvalidOperationException($"The configured service provider {serviceProvider.GetType()} does not support keyed services.");
        }

        // Resolve clients

        var clients = new Dictionary<IConfigCatClient, List<string>>();
        foreach (var clientName in ConfigCatBuilder.GetClientNamesFrom(this.serviceProvider))
        {
            var client = clientName == Options.DefaultName
                ? this.serviceProvider.GetRequiredService<IConfigCatClient>()
                : EnsureKeyedServiceProvider(keyedServiceProvider, this.serviceProvider).GetRequiredKeyedService<IConfigCatClient>(clientName);

            if (!clients.TryGetValue(client, out var clientNameList))
            {
                clients.Add(client, clientNameList = new(capacity: 1));
            }

            clientNameList.Add(clientName);
        }

        // If requested, wait for clients to reach the ready state 

        if (this.initMode.Value is null or ConfigCatInitMode.DoNotWaitForClientReady)
        {
            logger?.LogInformation($"All registered {nameof(IConfigCatClient)} services are created but may still be initializing.");
            return;
        }

        var throwOnInitFailure = ((ConfigCatInitMode.WaitForClientReady)this.initMode.Value).ThrowOnFailure;

        logger?.LogInformation($"Waiting for {{CLIENT_COUNT}} {nameof(IConfigCatClient)} service(s) to initialize...", clients.Count);

        var cacheStates = await Task.WhenAll(clients.Keys.Select(client => client.WaitForReadyAsync(cancellationToken)))
            .ConfigureAwait(TaskShim.ContinueOnCapturedContext);

        // Log or throw on failure

        if (logger is not null || throwOnInitFailure)
        {
            var uninitializedClients = clients.Keys
                .Zip(cacheStates, (client, cacheState) => (client, cacheState))
                .Where(item =>
                    item.cacheState == ClientCacheState.NoFlagData
                    && ((ConfigCatClient)item.client).Uses<AutoPollConfigService>())
                .Select(item => item.client)
                .ToArray();

            if (uninitializedClients.Length == 0)
            {
                logger?.LogInformation($"All registered {nameof(IConfigCatClient)} services are initialized and ready to evaluate feature flags.");
            }
            else
            {
                const string messageFormat = $"One or more {nameof(IConfigCatClient)} services failed to initialize within {nameof(AutoPoll.MaxInitWaitTime)}: {{0}}.";

                var clientNames = string.Join(", ", uninitializedClients
                    .SelectMany(client => clients[client])
                    .Select(clientName => clientName == Options.DefaultName ? "(default)" : "'" + clientName + "'"));

                if (throwOnInitFailure)
                {
                    throw new TimeoutException(string.Format(CultureInfo.CurrentCulture, messageFormat, clientNames));
                }
                else
                {
                    var message = string.Format(CultureInfo.InvariantCulture, messageFormat, "{CLIENT_KEYS}") + " They may still be able to initialize later.";
                    logger?.LogWarning(message, clientNames);
                }
            }
        }
    }
}
