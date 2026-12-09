// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using EnsureThat;
using Microsoft.Health.Fhir.Core.Features.Search;
using Microsoft.Health.Fhir.SqlServer.Features.Storage.TvpRowGeneration.Merge;
using Microsoft.Health.SqlServer.Features.Schema.Model;

namespace Microsoft.Health.Fhir.SqlServer.Features.Storage.TvpRowGeneration
{
    internal abstract class MergeSearchParameterRowGenerator<TSearchValue, TRow> : ITableValuedParameterRowGenerator<IReadOnlyList<MergeResourceWrapper>, TRow>
        where TRow : struct
    {
        private readonly SearchParameterToSearchValueTypeMap _searchParameterTypeMap;

        // Generated structs have no custom hashing. Full-field comparers avoid quadratic chains
        // when many distinct search rows share the resource type at the start of the struct.
        private readonly IEqualityComparer<TRow> _rowComparer;
        private bool _isInitialized;

        protected MergeSearchParameterRowGenerator(SqlServerFhirModel model, SearchParameterToSearchValueTypeMap searchParameterTypeMap, IEqualityComparer<TRow> rowComparer = null)
        {
            EnsureArg.IsNotNull(model, nameof(model));
            EnsureArg.IsNotNull(searchParameterTypeMap, nameof(searchParameterTypeMap));

            Model = model;
            _searchParameterTypeMap = searchParameterTypeMap;
            _rowComparer = rowComparer;
        }

        protected SqlServerFhirModel Model { get; }

        public virtual IEnumerable<TRow> GenerateRows(IReadOnlyList<MergeResourceWrapper> resources)
        {
            EnsureInitialized();

            var resultsForDedupping = new HashSet<TRow>(_rowComparer);

            foreach (var merge in resources.Where(_ => !_.ResourceWrapper.IsHistory)) // only current
            {
                if (merge.ResourceWrapper.SearchIndices == null)
                {
                    continue;
                }

                resultsForDedupping.Clear();
                var typeId = Model.GetResourceTypeId(merge.ResourceWrapper.ResourceTypeName);

                foreach (SearchIndexEntry v in merge.ResourceWrapper.SearchIndices)
                {
                    if (v.SearchParameter.VectorConfig != null || _searchParameterTypeMap.GetSearchValueType(v) != typeof(TSearchValue))
                    {
                        continue;
                    }

                    short searchParamId = Model.GetSearchParamId(v.SearchParameter.Url);
                    IEnumerable<TSearchValue> expandedValues = ExpandSearchValue(v);

                    if (expandedValues == null)
                    {
                        if (TryGenerateRow(typeId, merge.ResourceWrapper.ResourceSurrogateId, searchParamId, (TSearchValue)v.Value, resultsForDedupping, out TRow row))
                        {
                            yield return row;
                        }
                    }
                    else
                    {
                        foreach (var searchValue in expandedValues)
                        {
                            if (TryGenerateRow(typeId, merge.ResourceWrapper.ResourceSurrogateId, searchParamId, searchValue, resultsForDedupping, out TRow row))
                            {
                                yield return row;
                            }
                        }
                    }
                }
            }
        }

        protected void EnsureInitialized()
        {
            if (Volatile.Read(ref _isInitialized))
            {
                return;
            }

            Initialize();

            Volatile.Write(ref _isInitialized, true);
        }

        /// <summary>
        /// Expands a single <see cref="SearchIndexEntry"/> into multiple typed search values when
        /// needed (for example, composite search parameters). Returning <see langword="null"/> uses
        /// the single-value fast path without allocating an enumerable.
        /// </summary>
        /// <param name="entry">The search index entry to expand.</param>
        /// <returns>The expanded search values, or <see langword="null"/> to use <see cref="SearchIndexEntry.Value"/> directly.</returns>
        protected virtual IEnumerable<TSearchValue> ExpandSearchValue(SearchIndexEntry entry) => null;

        protected virtual void Initialize()
        {
        }

        internal abstract bool TryGenerateRow(short resourceTypeId, long resourceRecordId, short searchParamId, TSearchValue searchValue, HashSet<TRow> results, out TRow row);
    }
}
