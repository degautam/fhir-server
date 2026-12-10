// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// Process-wide outbound tripwire (rule R3). Every request sent by a real network handler
    /// (<see cref="SocketsHttpHandler"/>/<see cref="HttpClientHandler"/>) raises an event on the
    /// <c>HttpHandlerDiagnosticListener</c>, and every SQL connection open raises an event on the SqlClient listener.
    /// Substituted handlers do not raise these events, so any recorded entry is a real outbound attempt.
    /// The SecretsConfiguration collection is not parallelized, so <see cref="Reset"/> isolates each case.
    /// </summary>
    /// <remarks>
    /// The listener is process-wide, so it also sees the test runner's own traffic: the Microsoft Testing Platform telemetry
    /// extension (referenced by <c>xunit.v3.mtp-v2</c>) runs in the test process and posts its usage events to the Application
    /// Insights ingestion endpoint on a background flush, which can land inside any case. Such a request is attributed to the
    /// runner only when it is positively identified by <see cref="OutboundRequest.IsTestPlatformTelemetry"/> and is reported
    /// separately in <see cref="TestPlatformTelemetryRequests"/>; every other request stays in <see cref="HttpRequests"/>,
    /// which the cases assert to be empty. The host under test emits no event of the test-platform namespace, so the
    /// assertion that the host makes no outbound request is not weakened.
    /// </remarks>
    internal sealed class OutboundRequestTripwire : IObserver<DiagnosticListener>
    {
        private static readonly Lazy<OutboundRequestTripwire> LazyInstance = new(() =>
        {
            var tripwire = new OutboundRequestTripwire();
            DiagnosticListener.AllListeners.Subscribe(tripwire);
            return tripwire;
        });

        private readonly object _sync = new();
        private readonly List<OutboundRequest> _requests = new();
        private readonly List<IDisposable> _subscriptions = new();
        private int _sqlConnectionOpens;

        private OutboundRequestTripwire()
        {
        }

        public static OutboundRequestTripwire Instance => LazyInstance.Value;

        /// <summary>
        /// Gets the real outbound HTTP requests recorded since the last reset that are attributable to the host under test,
        /// i.e. every request except positively identified test-runner telemetry.
        /// </summary>
        public IReadOnlyList<OutboundRequest> HttpRequests => Snapshot(r => !r.IsTestPlatformTelemetry);

        /// <summary>
        /// Gets the test runner's own telemetry requests recorded since the last reset (excluded from <see cref="HttpRequests"/>).
        /// </summary>
        public IReadOnlyList<OutboundRequest> TestPlatformTelemetryRequests => Snapshot(r => r.IsTestPlatformTelemetry);

        public int SqlConnectionOpens
        {
            get
            {
                lock (_sync)
                {
                    return _sqlConnectionOpens;
                }
            }
        }

        public void Reset()
        {
            lock (_sync)
            {
                _requests.Clear();
                _sqlConnectionOpens = 0;
            }
        }

        /// <summary>
        /// Describes a request by name only, reading Application Insights event names from the payload without consuming it.
        /// </summary>
        internal static OutboundRequest Describe(HttpRequestMessage request)
        {
            return new OutboundRequest(
                request.Method.Method,
                request.RequestUri?.Host,
                request.RequestUri?.AbsolutePath,
                ReadTelemetryEventNames(request.Content));
        }

        /// <summary>
        /// Reads the event names of an Application Insights envelope batch (JSON lines, optionally gzip) without consuming the content:
        /// in-memory <see cref="ByteArrayContent"/> is copied, and seekable <see cref="StreamContent"/> is read and rewound to its
        /// original position. Any other content or an unreadable payload yields no names, so it can never be attributed to the runner.
        /// </summary>
        internal static IReadOnlyList<string> ReadTelemetryEventNames(HttpContent content)
        {
            var names = new List<string>();
            try
            {
                using var payload = new MemoryStream();
                switch (content)
                {
                    case ByteArrayContent bytes:
                        bytes.CopyTo(payload, null, CancellationToken.None);
                        break;
                    case StreamContent stream:
                        // Not disposed: the read stream wraps the content's own stream, which the handler still has to send.
                        Stream source = stream.ReadAsStream(CancellationToken.None);
                        if (!source.CanSeek)
                        {
                            return names;
                        }

                        long position = source.Position;
                        try
                        {
                            source.CopyTo(payload);
                        }
                        finally
                        {
                            source.Position = position;
                        }

                        break;
                    default:
                        return names;
                }

                payload.Position = 0;
                using Stream decoded = content.Headers.ContentEncoding.Contains("gzip", StringComparer.OrdinalIgnoreCase)
                    ? new GZipStream(payload, CompressionMode.Decompress, leaveOpen: true)
                    : payload;
                using var reader = new StreamReader(decoded, Encoding.UTF8);

                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    JsonNode item = JsonNode.Parse(line);
                    string name = item?["data"]?["baseData"]?["name"]?.GetValue<string>() ?? item?["name"]?.GetValue<string>();
                    names.Add(name ?? string.Empty);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or InvalidOperationException or NotSupportedException)
            {
                // Not an Application Insights envelope batch: no names, so the request stays attributed to the host under test.
                names.Clear();
            }

            return names;
        }

        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == "HttpHandlerDiagnosticListener")
            {
                lock (_sync)
                {
                    _subscriptions.Add(value.Subscribe(new Observer(this, OnHttpEvent), (_, _, _) => true));
                }
            }
            else if (value.Name.Contains("SqlClient", StringComparison.OrdinalIgnoreCase))
            {
                lock (_sync)
                {
                    _subscriptions.Add(value.Subscribe(new Observer(this, OnSqlEvent), (_, _, _) => true));
                }
            }
        }

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        private IReadOnlyList<OutboundRequest> Snapshot(Func<OutboundRequest, bool> predicate)
        {
            lock (_sync)
            {
                return _requests.Where(predicate).ToList();
            }
        }

        private void OnHttpEvent(KeyValuePair<string, object> evt)
        {
            // "System.Net.Http.Request" is raised once per request sent by a real handler, before the request is sent.
            if (evt.Key != "System.Net.Http.Request")
            {
                return;
            }

            if (evt.Value?.GetType().GetProperty("Request")?.GetValue(evt.Value) is HttpRequestMessage request)
            {
                OutboundRequest recorded = Describe(request);
                lock (_sync)
                {
                    _requests.Add(recorded);
                }
            }
        }

        private void OnSqlEvent(KeyValuePair<string, object> evt)
        {
            if (evt.Key.Contains("ConnectionOpenBefore", StringComparison.Ordinal))
            {
                lock (_sync)
                {
                    _sqlConnectionOpens++;
                }
            }
        }

        private sealed class Observer : IObserver<KeyValuePair<string, object>>
        {
            private readonly OutboundRequestTripwire _owner;
            private readonly Action<KeyValuePair<string, object>> _onNext;

            public Observer(OutboundRequestTripwire owner, Action<KeyValuePair<string, object>> onNext)
            {
                _owner = owner;
                _onNext = onNext;
            }

            public void OnCompleted()
            {
            }

            public void OnError(Exception error)
            {
            }

            public void OnNext(KeyValuePair<string, object> value)
            {
                _onNext(value);
            }
        }
    }
}
