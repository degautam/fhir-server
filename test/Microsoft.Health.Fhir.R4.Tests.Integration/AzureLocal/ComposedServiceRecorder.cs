// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// Records the R4 host's service collection exactly as the production <c>Startup.ConfigureServices</c> left it, before any
    /// test substitution (<c>ConfigureTestServices</c>) is applied, and also when <c>Startup.ConfigureServices</c> throws.
    /// This is the observation point of the frozen selection detectors ("a registered service whose implementation type full
    /// name contains ..."). It must be the last startup filter registered on the builder, so it wraps <c>Startup</c> directly.
    /// </summary>
#pragma warning disable CS0612, CS0618 // IStartupConfigureServicesFilter is obsolete; it is the only hook around Startup.ConfigureServices of a WebHostBuilder host, and TestHost uses it the same way.
    internal sealed class ComposedServiceRecorder : IStartupConfigureServicesFilter
#pragma warning restore CS0612, CS0618
    {
        private readonly object _sync = new();
        private List<ServiceDescriptor> _services;

        /// <summary>
        /// Gets the recorded service descriptors. Throws when <c>Startup.ConfigureServices</c> has not run.
        /// </summary>
        public IReadOnlyList<ServiceDescriptor> Services
        {
            get
            {
                lock (_sync)
                {
                    return _services ?? throw new InvalidOperationException("Startup.ConfigureServices has not run; nothing was recorded.");
                }
            }
        }

        public Action<IServiceCollection> ConfigureServices(Action<IServiceCollection> next)
        {
            return services =>
            {
                try
                {
                    next(services);
                }
                finally
                {
                    lock (_sync)
                    {
                        _services = services.ToList();
                    }
                }
            };
        }

        /// <summary>
        /// Gets the implementation type names of a descriptor (type, instance or keyed equivalents).
        /// </summary>
        public static IEnumerable<string> ImplementationTypeNames(ServiceDescriptor descriptor)
        {
            Type[] types = descriptor.IsKeyedService
                ? new[] { descriptor.KeyedImplementationType, descriptor.KeyedImplementationInstance?.GetType() }
                : new[] { descriptor.ImplementationType, descriptor.ImplementationInstance?.GetType() };

            return types.Where(t => t?.FullName != null).Select(t => t.FullName);
        }
    }
}
