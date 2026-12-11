// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Microsoft.Health.Fhir.Core.UnitTests.Features.Operations.ServiceCredentials
{
    /// <summary>
    /// Captures formatted log messages and structured values in memory.
    /// </summary>
    /// <typeparam name="T">The logger category type.</typeparam>
    internal sealed class CapturingLogger<T> : ILogger<T>
    {
        public ConcurrentQueue<string> Entries { get; } = new ConcurrentQueue<string>();

        public string AllText => string.Join(Environment.NewLine, Entries);

        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            var text = new StringBuilder(formatter(state, exception));
            if (state is IEnumerable<KeyValuePair<string, object>> values)
            {
                foreach (KeyValuePair<string, object> value in values)
                {
                    text.Append(" | ").Append(value.Key).Append('=').Append(value.Value);
                }
            }

            if (exception != null)
            {
                text.Append(" | ").Append(exception);
            }

            Entries.Enqueue(text.ToString());
        }
    }
}
