// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// Observes which OTLP exporters a composed OpenTelemetry provider (<c>TracerProvider</c>, <c>MeterProvider</c>,
    /// <c>LoggerProvider</c>) holds, and the endpoints they send to. The SDK keeps processors, readers and exporters in
    /// non-public members, so the provider's object graph is walked read-only (OpenTelemetry types and collections only).
    /// Nothing is selected or configured here: the test only reads what the production composition built. The one side effect is that
    /// a lazily created OTLP export client is materialized by the production factory (as the first export would do); no request is sent.
    /// </summary>
    internal static class TelemetryExporterInspector
    {
        private const int MaxProviderDepth = 16;
        private const int MaxExporterDepth = 6;

        private static readonly HashSet<string> OtlpExporterTypeNames = new(StringComparer.Ordinal) { "OtlpTraceExporter", "OtlpMetricExporter", "OtlpLogExporter" };

        /// <summary>
        /// Finds every OTLP exporter reachable from the provider, with the URIs it holds.
        /// </summary>
        public static IReadOnlyList<OtlpExporter> FindOtlpExporters(object provider)
        {
            var result = new List<OtlpExporter>();
            if (provider == null)
            {
                return result;
            }

            // Breadth-first from the provider to its exporters, then breadth-first from each exporter to the URIs it holds.
            foreach (object exporter in Reachable(provider, MaxProviderDepth, descendIntoProviders: true).Where(o => OtlpExporterTypeNames.Contains(o.GetType().Name)))
            {
                var found = new OtlpExporter(exporter.GetType().Name);
                found.Endpoints.AddRange(Reachable(exporter, MaxExporterDepth, descendIntoProviders: false).OfType<Uri>());
                result.Add(found);
            }

            return result;
        }

        /// <summary>
        /// Lists the exporter-related types reachable from a provider, for assertion messages.
        /// </summary>
        public static string Describe(object root)
        {
            return string.Join(" | ", Reachable(root, MaxProviderDepth, descendIntoProviders: true).Select(o => o.GetType().FullName).Where(n => n.Contains("Otlp", StringComparison.Ordinal) || n.Contains("Export", StringComparison.Ordinal) || n.Contains("Uri", StringComparison.Ordinal)).Distinct());
        }

        private static IEnumerable<object> Reachable(object root, int maxDepth, bool descendIntoProviders)
        {
            var visited = new HashSet<object>(ReferenceEqualityComparer.Instance) { root };
            var queue = new Queue<(object Value, int Depth)>();
            queue.Enqueue((root, 0));

            while (queue.Count > 0)
            {
                (object value, int depth) = queue.Dequeue();
                yield return value;

                if (depth >= maxDepth || value is Uri)
                {
                    continue;
                }

                foreach (object child in Children(value))
                {
                    if (child == null || (!descendIntoProviders && child is OpenTelemetry.BaseProvider))
                    {
                        continue;
                    }

                    if (child.GetType().IsValueType || visited.Add(child))
                    {
                        queue.Enqueue((child, depth + 1));
                    }
                }
            }
        }

        private static IEnumerable<object> Children(object value)
        {
            Type type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is string || value is Delegate || value is Type || value is MemberInfo)
            {
                yield break;
            }

            if (value is Array array)
            {
                if (!type.GetElementType().IsValueType)
                {
                    foreach (object item in array)
                    {
                        yield return item;
                    }
                }

                yield break;
            }

            string ns = type.Namespace ?? string.Empty;

            // The OTLP exporter creates its export client lazily (LazyExportClient over Lazy<IExportClient>). Reading Value materializes the
            // production client exactly as the first export would (it builds the HttpClient through IHttpClientFactory; no request is sent).
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Lazy<>)
                && (type.GetGenericArguments()[0].Namespace ?? string.Empty).StartsWith("OpenTelemetry", StringComparison.Ordinal))
            {
                yield return type.GetProperty(nameof(Lazy<object>.Value)).GetValue(value);
                yield break;
            }

            if (!ns.StartsWith("OpenTelemetry", StringComparison.Ordinal) && !ns.StartsWith("System.Collections", StringComparison.Ordinal))
            {
                yield break;
            }

            for (Type current = type; current != null && current != typeof(object); current = current.BaseType)
            {
                foreach (FieldInfo field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (!field.FieldType.IsPointer && !field.FieldType.IsByRefLike)
                    {
                        yield return field.GetValue(value);
                    }
                }
            }
        }

        /// <summary>An OTLP exporter found on a provider.</summary>
        internal sealed class OtlpExporter
        {
            public OtlpExporter(string typeName)
            {
                TypeName = typeName;
            }

            public string TypeName { get; }

            public List<Uri> Endpoints { get; } = new();

            public override string ToString()
            {
                return $"{TypeName} [{string.Join(", ", Endpoints)}]";
            }
        }
    }
}
