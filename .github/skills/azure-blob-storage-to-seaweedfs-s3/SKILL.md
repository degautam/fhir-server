---
name: azure-blob-storage-to-seaweedfs-s3
description: Migrate a .NET application from Azure Blob Storage (Azure.Storage.Blobs) to S3-compatible object storage on SeaweedFS for Azure Local, using the AWS SDK for .NET (AWSSDK.S3) behind the application's existing storage interface, with the provider chosen from configuration.
---

# Azure Blob Storage to SeaweedFS (S3) on Azure Local

Azure Storage isn't available on Azure Local. On Azure Local the application keeps its objects in
SeaweedFS, an open-source object store that runs in the cluster and serves an S3 API. The application
calls it with the AWS SDK for .NET.

This skill follows the library's approach: add an S3 implementation next to the Blob implementation,
behind one interface, and choose it at startup from configuration. The same container image then runs
on Azure and on Azure Local.

| | |
|---|---|
| Guide | [Azure Storage account → Azure Local](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/storage-account/README.md) |
| Alternative | [SeaweedFS](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/storage-account/alternatives/seaweedfs.md) |
| Recipe | [`Radius.Storage/objectStorage` on SeaweedFS](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipes/object-storage/azure-local/seaweedfs/seaweedfs-objectstorage.bicep) |
| Portability class | `adapter-required` |
| Status | Draft. Based on the library's samples; not yet validated by a customer port. |

## When to use

Use this skill when the rulebook maps Azure Blob Storage to SeaweedFS (S3), and the application uses
`Azure.Storage.Blobs` (`BlobServiceClient`, `BlobContainerClient`, `BlobClient`, `BlockBlobClient`).

Don't use it for Azure Files, queues or tables, or for append and page blobs, change feed or Event Grid
events. These have no direct S3 equivalent. Record them as gaps instead.

## Inputs from the rulebook

- Whether the Azure path stays (both targets, the default) or is removed (Azure Local only).
- The connection name in the application definition, for example `ARCHIVE` or `BULKDATA`.
- Whether objects must be copied from Blob Storage, which is outside this skill.

## What carries over

- The data model: containers become buckets, blobs become objects, with the same names, prefixes,
  content types and user metadata.
- The payloads and the application logic behind the storage interface.

## Steps

1. **Find every Blob Storage call.** List each use of `Azure.Storage.Blobs` and each place a Blob client
   is created, including credentials (`DefaultAzureCredential`, `ManagedIdentityCredential`, connection
   strings, SAS). Record the Blob features each call relies on (see [Feature map](#feature-map)).
2. **Put storage behind one interface** if it isn't already. Move the Blob calls into one class that
   implements it, without changing behavior. Callers depend only on the interface.
3. **Add `AWSSDK.S3`** to the project that holds the storage classes. Use central package management if
   the repository has it (`Directory.Packages.props`).
4. **Add an S3 implementation of the same interface.** Create `AmazonS3Client` with:
   - `ServiceURL` set to the endpoint from configuration
   - `ForcePathStyle = true`
   - `AuthenticationRegion = "us-east-1"`
   - `BasicAWSCredentials` from the access key and secret key in configuration
5. **Map each operation** with the table in [Operation map](#operation-map). Keep the interface's
   behavior: overwrites, missing objects, errors and ordering stay the same for callers.
6. **Choose the implementation at startup** from configuration, in dependency injection. Use a provider
   setting (`AzureBlob` or `S3`). If the application has no provider setting, use S3 when the connection
   carries access keys, as the library's sample does. Never fall back silently from one provider to the
   other.
7. **Create the bucket once, at startup, if it's missing.** Ignore `BucketAlreadyOwnedByYou` and
   `BucketAlreadyExists` only. Don't create it on each write.
8. **Wire the settings** to the Radius connection values in [Configuration](#configuration).
9. **Add tests** for the S3 implementation (see [Verification](#verification)).
10. **If the rulebook says Azure Local only,** remove the Blob implementation, `Azure.Storage.Blobs`
    and any credential package used only by it, in a separate commit.

## Operation map

| Blob Storage | S3 (`AmazonS3Client`) | Notes |
|---|---|---|
| `BlobContainerClient.CreateIfNotExistsAsync` | `PutBucketAsync` | Ignore `BucketAlreadyOwnedByYou` and `BucketAlreadyExists` only. |
| `BlobClient.UploadAsync(stream, overwrite: true)` | `PutObjectAsync` | S3 always overwrites. |
| `UploadAsync(..., overwrite: false)` | `PutObjectAsync` with `IfNoneMatch = "*"`, or check first | Conditional writes depend on the SeaweedFS version. Check, or keep the check in code. |
| `BlockBlobClient.StageBlockAsync` / `CommitBlockListAsync` | `InitiateMultipartUploadAsync`, `UploadPartAsync`, `CompleteMultipartUploadAsync` | Parts are at least 5 MiB, except the last. Abort the upload on failure. |
| `AppendBlobClient.AppendBlockAsync` | No equivalent | Rewrite the whole object, or write numbered parts. |
| `BlobClient.DownloadContentAsync` / `DownloadStreamingAsync` / `OpenReadAsync` | `GetObjectAsync`, read `ResponseStream` | Dispose the response. |
| Ranged download (`HttpRange`) | `GetObjectAsync` with `ByteRange` | |
| `GetPropertiesAsync` (length, ETag, content type, metadata) | `GetObjectMetadataAsync` | S3 ETags are quoted, and multipart ETags aren't an MD5. Compare them as opaque values. |
| `ExistsAsync` | `GetObjectMetadataAsync`, catch `NotFound` | |
| `DeleteIfExistsAsync` | `DeleteObjectAsync` | S3 succeeds when the object is missing. |
| `GetBlobsAsync(prefix)` | `ListObjectsV2Async` with `Prefix`, paging on `ContinuationToken` | Read every page. |
| `GetBlobsByHierarchyAsync(delimiter)` | `ListObjectsV2Async` with `Delimiter`, read `CommonPrefixes` | |
| `GenerateSasUri` | `GetPreSignedURL` | The URL must use an endpoint the client can reach. |
| Blob leases | No equivalent | Use a lock in the application's database, or drop it if not needed. |
| Metadata, index tags | User metadata (`x-amz-meta-*`), object tags | Metadata keys are case-insensitive and limited in size. |

## Feature map

| Blob Storage | On SeaweedFS | |
|---|---|---|
| Access tiers, archive | Lifecycle rules, tiered storage across disks | No archive tier |
| Versioning, soft delete | Versioning | |
| Immutable storage | Object Lock with retention and legal hold | |
| Shared access signatures | Presigned URLs | |
| Entra ID role assignments | S3 access keys per namespace, bucket policies | |
| Workload identity | STS with OpenID Connect tokens | Not used by the library's sample |

## Configuration

The library's Recipe Pack gives the container these values through the Radius connection. `<NAME>` is
the connection name in the application definition, in upper case.

| Variable | Value | From |
|---|---|---|
| `CONNECTION_<NAME>_ENDPOINT` | HTTPS endpoint of the S3 store | The SeaweedFS Recipe |
| `CONNECTION_<NAME>_CONTAINERNAME` | Bucket name, `<namespace>.<containerName>` | The SeaweedFS Recipe |
| `CONNECTION_<NAME>_ACCESSKEYID` | S3 access key | Platform Secret, given by the Recipe Pack |
| `CONNECTION_<NAME>_SECRETACCESSKEY` | S3 secret key | Platform Secret, given by the Recipe Pack |
| `SSL_CERT_FILE` | Site CA bundle | The Recipe Pack, on every container |

- Read these names, or map them to the application's own settings in the application definition with
  Kubernetes `$(VAR)` expansion, which the library's container Recipe supports. Don't rename them in the
  Recipe Pack.
- Don't hard-code an endpoint, bucket or key. Don't log the keys.
- Trust the site CA through `SSL_CERT_FILE`. Don't disable certificate validation.
- One bucket can hold several logical containers as key prefixes. The Recipe returns one bucket per
  resource.

## Sample code

```csharp
public sealed class S3ObjectStore : IObjectStore
{
    private readonly IAmazonS3 _s3;
    private readonly string _bucket;

    public S3ObjectStore(IOptions<S3StorageOptions> options)
    {
        S3StorageOptions o = options.Value;
        _bucket = o.Bucket;
        _s3 = new AmazonS3Client(
            new BasicAWSCredentials(o.AccessKey, o.SecretKey),
            new AmazonS3Config
            {
                ServiceURL = o.Endpoint,
                ForcePathStyle = true,
                AuthenticationRegion = "us-east-1",
            });
    }

    public async Task<IReadOnlyList<string>> ListAsync(string prefix, CancellationToken cancellationToken)
    {
        var keys = new List<string>();
        var request = new ListObjectsV2Request { BucketName = _bucket, Prefix = prefix };
        ListObjectsV2Response response;
        do
        {
            response = await _s3.ListObjectsV2Async(request, cancellationToken);
            keys.AddRange(response.S3Objects.Select(o => o.Key));
            request.ContinuationToken = response.NextContinuationToken;
        }
        while (response.IsTruncated == true);

        return keys;
    }
}
```

```csharp
// Startup: choose the implementation from configuration.
services.AddSingleton<IObjectStore>(sp =>
    configuration["Storage:Provider"] switch
    {
        "S3" => ActivatorUtilities.CreateInstance<S3ObjectStore>(sp),
        "AzureBlob" => ActivatorUtilities.CreateInstance<BlobObjectStore>(sp),
        var p => throw new InvalidOperationException($"Unknown storage provider '{p}'."),
    });
```

## Don't

- Don't add an Azure endpoint, Azure SDK or Entra ID dependency to the S3 path.
- Don't fall back from S3 to Blob Storage, or the reverse, when a call fails.
- Don't swallow authorization, network or not-found errors that callers rely on.
- Don't change the storage interface's public shape unless the rulebook allows it.
- Don't copy existing data. Moving objects from Blob Storage is a separate task, for example with
  [rclone](https://rclone.org/).

## Verification

- `dotnet build` succeeds, and existing tests pass.
- Unit tests for the S3 implementation cover: overwrite, read back the same bytes, missing object, every
  page of a listing, and errors passed to the caller.
- An integration test against SeaweedFS in a container (`weed server -s3`) creates the bucket, writes,
  reads, lists and deletes. Report it as unverified if no container runtime is available.
- With the S3 provider selected, no Blob client is created. Search the S3 code path for `Azure.`
  namespaces.
- No access key, secret key or endpoint is in source or committed configuration.

## Known limitations

- No leases, append blobs or page blobs. Code that relies on them needs another approach.
- Multipart ETags aren't MD5 hashes.
- The site runs SeaweedFS: capacity, backups and upgrades are its own.
- See [Limitations observed in the sample](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/storage-account/README.md).
