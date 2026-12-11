// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Linq;
using Azure.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Health.Fhir.Core.Features.Operations;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// Construction tripwire for service credentials (rule R4), observed at the production seam task 006 provides: the DI registrations of
    /// <see cref="TokenCredential"/> and <see cref="IAccessTokenProvider"/> (and of every service type deriving from them, such as
    /// <c>AzureAccessTokenProvider</c> registered as itself).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="Wrap"/> runs after the production <c>Startup.ConfigureServices</c> and the boundary substitutions. It moves each matching
    /// descriptor, unchanged, to a private service key and registers in its place a factory with the same lifetime that resolves the keyed
    /// original and records the instance. The container therefore still selects the constructor and lifetime exactly as in production; the test
    /// only observes which instances it constructs. An <see cref="IAccessTokenProvider"/> is also recorded with the credential it holds
    /// (<c>AzureAccessTokenProvider</c> creates its <c>ManagedIdentityCredential</c> in its constructor).
    /// </para>
    /// <para>
    /// It also listens to the <c>Azure-Identity</c> event source, which every <c>Azure.Identity</c> credential writes to when a token is
    /// requested (<c>GetToken</c>, <c>GetTokenSucceeded</c>, <c>GetTokenFailed</c>). Azure credentials created outside DI are covered by
    /// their own seams: Key Vault by <c>IKeyVaultSecretClientFactory</c>, Blob by the substituted client initializers, Cosmos and embeddings by
    /// not being registered on Azure Local.
    /// </para>
    /// </remarks>
    internal sealed class CredentialConstructionRecorder : IDisposable
    {
        public const string AzureIdentityAssemblyName = "Azure.Identity";

        /// <summary>
        /// The namespace of the Azure credential types. Since Azure.Identity 1.18 the credentials (<c>DefaultAzureCredential</c>,
        /// <c>ManagedIdentityCredential</c>, ...) are defined in the <c>Azure.Core</c> assembly and type-forwarded from <c>Azure.Identity</c>,
        /// so an assembly-name check alone would miss them; the namespace identifies them in either packaging.
        /// </summary>
        public const string AzureIdentityNamespace = "Azure.Identity";

        private readonly object _sync = new();
        private readonly HashSet<object> _instances = new(ReferenceEqualityComparer.Instance);
        private readonly List<object> _ordered = new();
        private readonly IdentityEventListener _listener = new();

        /// <summary>
        /// Gets the distinct credential and token-provider instances constructed through DI, in construction order.
        /// </summary>
        public IReadOnlyList<object> Constructed
        {
            get
            {
                lock (_sync)
                {
                    return _ordered.ToList();
                }
            }
        }

        /// <summary>
        /// Gets every distinct <c>Azure.Identity</c> credential constructed through the seam: resolved directly, or held by a resolved
        /// <see cref="IAccessTokenProvider"/>.
        /// </summary>
        public IReadOnlyList<TokenCredential> AzureIdentityCredentials
        {
            get
            {
                var result = new HashSet<TokenCredential>(ReferenceEqualityComparer.Instance);
                foreach (object instance in Constructed)
                {
                    if (instance is TokenCredential credential && IsAzureIdentity(credential))
                    {
                        result.Add(credential);
                    }

                    if (instance is IAccessTokenProvider provider && provider.TokenCredential is TokenCredential held && IsAzureIdentity(held))
                    {
                        result.Add(held);
                    }
                }

                return result.ToList();
            }
        }

        /// <summary>
        /// Gets the names of the <c>Azure-Identity</c> events written since this recorder was created (token requests by any
        /// <c>Azure.Identity</c> credential in the process).
        /// </summary>
        public IReadOnlyList<string> AzureIdentityEvents => _listener.Events;

        /// <summary>
        /// Gets the number of descriptors wrapped by the last <see cref="Wrap"/>.
        /// </summary>
        public int WrappedDescriptors { get; private set; }

        /// <summary>
        /// Gets a value indicating whether <paramref name="instance"/> is an Azure credential type: a type of the <c>Azure.Identity</c>
        /// namespace (wherever it is defined) or of the <c>Azure.Identity</c> assembly.
        /// </summary>
        public static bool IsAzureIdentity(object instance)
        {
            if (instance == null)
            {
                return false;
            }

            Type type = instance.GetType();
            return string.Equals(type.Namespace, AzureIdentityNamespace, StringComparison.Ordinal)
                || (type.Namespace?.StartsWith(AzureIdentityNamespace + ".", StringComparison.Ordinal) ?? false)
                || string.Equals(type.Assembly.GetName().Name, AzureIdentityAssemblyName, StringComparison.Ordinal);
        }

        /// <summary>
        /// Wraps every non-keyed descriptor whose service type is or derives from <see cref="TokenCredential"/> or
        /// <see cref="IAccessTokenProvider"/>. Use it as the last <c>ConfigureTestServices</c> callback.
        /// </summary>
        public void Wrap(IServiceCollection services)
        {
            int wrapped = 0;
            for (int i = 0; i < services.Count; i++)
            {
                ServiceDescriptor descriptor = services[i];
                if (descriptor.IsKeyedService || descriptor.ServiceType.IsGenericTypeDefinition || !IsCredentialServiceType(descriptor.ServiceType))
                {
                    continue;
                }

                var key = new SeamKey(i);
                services.Add(Keyed(descriptor, key));
                Type serviceType = descriptor.ServiceType;
                services[i] = ServiceDescriptor.Describe(serviceType, provider => Record(provider.GetRequiredKeyedService(serviceType, key)), descriptor.Lifetime);
                wrapped++;
            }

            WrappedDescriptors = wrapped;
        }

        public void Dispose()
        {
            _listener.Dispose();
        }

        private static bool IsCredentialServiceType(Type type)
        {
            return typeof(TokenCredential).IsAssignableFrom(type) || typeof(IAccessTokenProvider).IsAssignableFrom(type);
        }

        private static ServiceDescriptor Keyed(ServiceDescriptor descriptor, object key)
        {
            if (descriptor.ImplementationInstance != null)
            {
                return new ServiceDescriptor(descriptor.ServiceType, key, descriptor.ImplementationInstance);
            }

            if (descriptor.ImplementationFactory != null)
            {
                Func<IServiceProvider, object> factory = descriptor.ImplementationFactory;
                return new ServiceDescriptor(descriptor.ServiceType, key, (provider, _) => factory(provider), descriptor.Lifetime);
            }

            return new ServiceDescriptor(descriptor.ServiceType, key, descriptor.ImplementationType, descriptor.Lifetime);
        }

        private object Record(object instance)
        {
            lock (_sync)
            {
                if (instance != null && _instances.Add(instance))
                {
                    _ordered.Add(instance);
                }
            }

            return instance;
        }

        private sealed record SeamKey(int Index);

        private sealed class IdentityEventListener : EventListener
        {
            private readonly ConcurrentQueue<string> _events = new();

            public IReadOnlyList<string> Events => _events.ToList();

            protected override void OnEventSourceCreated(EventSource eventSource)
            {
                // Called also from the base constructor for sources that already exist, so no field is used here.
                if (eventSource.Name == "Azure-Identity")
                {
                    EnableEvents(eventSource, EventLevel.Verbose);
                }
            }

            protected override void OnEventWritten(EventWrittenEventArgs eventData)
            {
                if (eventData.EventSource.Name == "Azure-Identity")
                {
                    _events?.Enqueue(eventData.EventName ?? eventData.EventId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }
    }
}
