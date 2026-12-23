using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;
using ImageCompressor.Storage.Interfaces;
using ImageCompressor.Storage.Options;
using Microsoft.Extensions.Options;

namespace ImageCompressor.Storage.Services;

internal class S3StorageService(
    IAmazonS3 s3Client,
    IOptions<AwsOptions> options) : IStorageService
{
    private readonly AwsOptions _options = options.Value;

    public async Task UploadAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        // TransferUtility switches to a multipart upload for large streams (a single PUT is limited to 5 GB).
        using var transferUtility = new TransferUtility(s3Client);
        await transferUtility.UploadAsync(new TransferUtilityUploadRequest
        {
            BucketName = _options.BucketName,
            Key = key,
            InputStream = content,
            ContentType = contentType,
            AutoCloseStream = false
        }, ct);
    }

    public async Task<StoredObject?> DownloadAsync(string key, CancellationToken ct = default)
    {
        try
        {
            var response = await s3Client.GetObjectAsync(_options.BucketName, key, ct);
            return new StoredObject(response.ResponseStream, response.Headers.ContentType, response.ContentLength);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<StoredObject?> OpenSeekableAsync(string key, CancellationToken ct = default)
    {
        try
        {
            var metadata = await s3Client.GetObjectMetadataAsync(_options.BucketName, key, ct);
            return new StoredObject(
                new S3SeekableStream(s3Client, _options.BucketName, key, metadata.ContentLength),
                metadata.Headers.ContentType,
                metadata.ContentLength);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default)
    {
        try
        {
            await s3Client.DeleteObjectAsync(_options.BucketName, key, ct);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Already gone.
        }
    }
}
