namespace Test.Shared.Suites
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Http;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.Json;
    using System.Threading.Tasks;
    using Amazon.S3;
    using Amazon.S3.Model;

    /// <summary>
    /// Integration tests for AWS signature validation via the Less3 server.
    /// </summary>
    public class SignatureValidationApiTests : TestSuite
    {
        #region Public-Members

        /// <summary>
        /// The display name of this test suite.
        /// </summary>
        public override string Name => "Signature Validation API Tests";

        #endregion

        #region Public-Methods

        /// <summary>
        /// Runs all signature validation tests.
        /// </summary>
        public override async Task RunTestsAsync()
        {
            using Less3TestServer server = new Less3TestServer(validateSignatures: true);
            await server.StartAsync().ConfigureAwait(false);

            string userId = Test.Shared.TestIds.User();
            string credentialId = Test.Shared.TestIds.Credential();
            string bucketId = Test.Shared.TestIds.Bucket();
            string bucketName = "s3-signature-test-" + Test.Shared.TestIds.Suffix().Substring(0, 8);

            try
            {
                await SetupUserAndCredential(server, userId, credentialId).ConfigureAwait(false);
                await SetupBucket(server, userId, bucketId, bucketName).ConfigureAwait(false);

                await RunTest("S3_Signature_CreateBucket", async () =>
                {
                    string createdBucketName = bucketName + "-created";
                    PutBucketResponse response = await server.S3Client.PutBucketAsync(new PutBucketRequest
                    {
                        BucketName = createdBucketName
                    }).ConfigureAwait(false);

                    AssertEqual(HttpStatusCode.OK, response.HttpStatusCode);

                    DeleteBucketResponse deleteResponse = await server.S3Client.DeleteBucketAsync(new DeleteBucketRequest
                    {
                        BucketName = createdBucketName
                    }).ConfigureAwait(false);
                    AssertTrue(
                        deleteResponse.HttpStatusCode == HttpStatusCode.NoContent || deleteResponse.HttpStatusCode == HttpStatusCode.OK,
                        $"Expected 204 or 200 but got {(int)deleteResponse.HttpStatusCode}");
                });

                await RunTest("S3_Signature_ListBuckets", async () =>
                {
                    ListBucketsResponse response = await server.S3Client.ListBucketsAsync().ConfigureAwait(false);
                    AssertEqual(HttpStatusCode.OK, response.HttpStatusCode);
                    AssertTrue(response.Buckets.Exists(b => string.Equals(b.BucketName, bucketName, StringComparison.Ordinal)));
                });

                await RunTest("S3_Signature_PutObject", async () =>
                {
                    PutObjectResponse response = await server.S3Client.PutObjectAsync(new PutObjectRequest
                    {
                        BucketName = bucketName,
                        Key = "sig-test.txt",
                        ContentBody = "signature test content",
                        ContentType = "text/plain"
                    }).ConfigureAwait(false);

                    AssertEqual(HttpStatusCode.OK, response.HttpStatusCode);
                });

                await RunTest("S3_Signature_GetAndHeadObject", async () =>
                {
                    GetObjectMetadataResponse metadataResponse = await server.S3Client.GetObjectMetadataAsync(new GetObjectMetadataRequest
                    {
                        BucketName = bucketName,
                        Key = "sig-test.txt"
                    }).ConfigureAwait(false);
                    AssertEqual(HttpStatusCode.OK, metadataResponse.HttpStatusCode);

                    using GetObjectResponse response = await server.S3Client.GetObjectAsync(new GetObjectRequest
                    {
                        BucketName = bucketName,
                        Key = "sig-test.txt"
                    }).ConfigureAwait(false);

                    AssertEqual(HttpStatusCode.OK, response.HttpStatusCode);
                    using StreamReader reader = new StreamReader(response.ResponseStream, Encoding.UTF8, true, 1024, leaveOpen: true);
                    string body = await reader.ReadToEndAsync().ConfigureAwait(false);
                    AssertEqual("signature test content", body);
                });

                await RunTest("S3_Signature_PutBucketTagging", async () =>
                {
                    PutBucketTaggingResponse response = await server.S3Client.PutBucketTaggingAsync(new PutBucketTaggingRequest
                    {
                        BucketName = bucketName,
                        TagSet = new List<Tag>
                        {
                            new Tag { Key = "Signed", Value = "true" }
                        }
                    }).ConfigureAwait(false);

                    AssertEqual(HttpStatusCode.OK, response.HttpStatusCode);
                });

                await RunTest("S3_Signature_InitiateMultipartUpload", async () =>
                {
                    InitiateMultipartUploadResponse response = await server.S3Client.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
                    {
                        BucketName = bucketName,
                        Key = "sig-multipart.txt",
                        ContentType = "text/plain"
                    }).ConfigureAwait(false);

                    AssertEqual(HttpStatusCode.OK, response.HttpStatusCode);
                    AssertNotNull(response.UploadId);
                });

                await RunTest("S3_Signature_DeleteMultiple", async () =>
                {
                    await server.S3Client.PutObjectAsync(new PutObjectRequest
                    {
                        BucketName = bucketName,
                        Key = "del1.txt",
                        ContentBody = "1"
                    }).ConfigureAwait(false);

                    await server.S3Client.PutObjectAsync(new PutObjectRequest
                    {
                        BucketName = bucketName,
                        Key = "del2.txt",
                        ContentBody = "2"
                    }).ConfigureAwait(false);

                    DeleteObjectsResponse response = await server.S3Client.DeleteObjectsAsync(new DeleteObjectsRequest
                    {
                        BucketName = bucketName,
                        Objects = new List<KeyVersion>
                        {
                            new KeyVersion { Key = "del1.txt" },
                            new KeyVersion { Key = "del2.txt" }
                        }
                    }).ConfigureAwait(false);

                    AssertEqual(HttpStatusCode.OK, response.HttpStatusCode);
                    AssertEqual(2, response.DeletedObjects.Count);
                });

                await RunTest("S3_Signature_WrongSecretRejected", async () =>
                {
                    using IAmazonS3 wrongClient = server.CreateS3Client(secretKey: "WRONG_SECRET_KEY_FOR_TESTING_1234567");

                    AmazonS3Exception exception = await AssertThrowsAsync<AmazonS3Exception>(async () =>
                    {
                        await wrongClient.ListBucketsAsync().ConfigureAwait(false);
                    }).ConfigureAwait(false);

                    AssertEqual(HttpStatusCode.Forbidden, exception.StatusCode);
                });

                await RunTest("S3_Signature_UnknownAccessKeyRejected", async () =>
                {
                    using IAmazonS3 unknownClient = server.CreateS3Client(accessKey: "AKIAUNKNOWNKEYEXAMPLE", secretKey: "SomeRandomSecretKeyForTestPurposes123");

                    await AssertThrowsAsync<Exception>(async () =>
                    {
                        await unknownClient.ListBucketsAsync().ConfigureAwait(false);
                    }).ConfigureAwait(false);
                });

                await RunTest("S3_Signature_V2Rejected", async () =>
                {
                    HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, server.BaseUrl + "/");
                    request.Headers.TryAddWithoutValidation("Authorization", $"AWS {server.AccessKey}:somesignature");
                    request.Headers.TryAddWithoutValidation("Date", DateTime.UtcNow.ToString("R"));

                    HttpResponseMessage response = await server.HttpClient.SendAsync(request).ConfigureAwait(false);
                    AssertEqual(HttpStatusCode.Forbidden, response.StatusCode);

                    string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    AssertContains(body, "SignatureDoesNotMatch");
                });

                // Signed payloads (x-amz-content-sha256 is the body's SHA-256) are verified by S3Server as Less3 streams
                // the body to disk; a body that does not match is 400 XAmzContentSHA256Mismatch and nothing is stored.
                await RunTest("S3_Signature_PayloadHash_MatchStored", async () =>
                {
                    byte[] data = PatternBytes(1024 * 1024 + 7, 0);
                    (HttpStatusCode status, string body) = await SendSignedPutAsync(server, "/" + bucketName + "/payload-ok.bin", data, Sha256Hex(data)).ConfigureAwait(false);
                    AssertEqual(HttpStatusCode.OK, status, body);

                    using GetObjectResponse get = await server.S3Client.GetObjectAsync(bucketName, "payload-ok.bin").ConfigureAwait(false);
                    using MemoryStream ms = new MemoryStream();
                    await get.ResponseStream.CopyToAsync(ms).ConfigureAwait(false);
                    AssertEqual(Sha256Hex(data), Sha256Hex(ms.ToArray()), "stored body");
                });

                await RunTest("S3_Signature_PayloadHash_MismatchRejectedAndNotStored", async () =>
                {
                    byte[] signedOver = PatternBytes(1024 * 1024 + 7, 0);
                    byte[] sent = PatternBytes(1024 * 1024 + 7, 0);
                    sent[sent.Length - 1] ^= 0xFF;

                    (HttpStatusCode status, string body) = await SendSignedPutAsync(server, "/" + bucketName + "/payload-bad.bin", sent, Sha256Hex(signedOver)).ConfigureAwait(false);
                    AssertEqual(HttpStatusCode.BadRequest, status, body);
                    AssertContains(body, "<Code>XAmzContentSHA256Mismatch</Code>");
                    AssertContains(body, "<ClientComputedContentSHA256>" + Sha256Hex(signedOver) + "</ClientComputedContentSHA256>");
                    AssertContains(body, "<S3ComputedContentSHA256>" + Sha256Hex(sent) + "</S3ComputedContentSHA256>");

                    HttpStatusCode getStatus = HttpStatusCode.OK;
                    try
                    {
                        using GetObjectResponse get = await server.S3Client.GetObjectAsync(bucketName, "payload-bad.bin").ConfigureAwait(false);
                    }
                    catch (AmazonS3Exception e)
                    {
                        getStatus = e.StatusCode;
                    }

                    AssertEqual(HttpStatusCode.NotFound, getStatus, "nothing stored");
                });

                await RunTest("S3_Signature_PayloadHash_InvalidValue", async () =>
                {
                    (HttpStatusCode status, string body) = await SendSignedPutAsync(server, "/" + bucketName + "/payload-invalid.bin", Encoding.UTF8.GetBytes("hello"), "abc").ConfigureAwait(false);
                    AssertEqual(HttpStatusCode.BadRequest, status, body);
                    AssertContains(body, "<Code>InvalidArgument</Code>");
                    AssertContains(body, "<ArgumentName>x-amz-content-sha256</ArgumentName>");
                });
            }
            finally
            {
                try { await server.AdminDeleteAsync($"buckets/{bucketId}?destroy=true").ConfigureAwait(false); } catch { }
                try { await server.AdminDeleteAsync($"credentials/{credentialId}").ConfigureAwait(false); } catch { }
                try { await server.AdminDeleteAsync($"users/{userId}").ConfigureAwait(false); } catch { }
            }
        }

        #endregion

        #region Private-Methods

        private static byte[] PatternBytes(int length, int seed)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++) data[i] = (byte)((i * 31 + seed) & 0xFF);
            return data;
        }

        private static string Sha256Hex(byte[] data)
        {
            return Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        }

        private static byte[] HmacSha256(byte[] key, string data)
        {
            return HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));
        }

        /// <summary>
        /// PUT a body with a Signature Version 4 Authorization header signed over the given x-amz-content-sha256 value.
        /// </summary>
        private static async Task<(HttpStatusCode, string)> SendSignedPutAsync(Less3TestServer server, string path, byte[] body, string payloadHash)
        {
            const string region = "us-west-1";
            DateTime now = DateTime.UtcNow;
            string amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'");
            string date = now.ToString("yyyyMMdd");
            string host = new Uri(server.BaseUrl).Authority;

            string canonical = "PUT\n" + path + "\n\n"
                + "host:" + host + "\n"
                + "x-amz-content-sha256:" + payloadHash + "\n"
                + "x-amz-date:" + amzDate + "\n\n"
                + "host;x-amz-content-sha256;x-amz-date\n"
                + payloadHash;
            string scope = date + "/" + region + "/s3/aws4_request";
            string stringToSign = "AWS4-HMAC-SHA256\n" + amzDate + "\n" + scope + "\n" + Sha256Hex(Encoding.UTF8.GetBytes(canonical));

            byte[] key = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + server.SecretKey), date);
            key = HmacSha256(key, region);
            key = HmacSha256(key, "s3");
            key = HmacSha256(key, "aws4_request");
            string signature = Convert.ToHexString(HmacSha256(key, stringToSign)).ToLowerInvariant();

            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Put, server.BaseUrl + path);
            request.Headers.Host = host;
            request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
            request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
            request.Headers.TryAddWithoutValidation("Authorization",
                "AWS4-HMAC-SHA256 Credential=" + server.AccessKey + "/" + scope + ", SignedHeaders=host;x-amz-content-sha256;x-amz-date, Signature=" + signature);
            request.Content = new ByteArrayContent(body);

            using HttpResponseMessage response = await server.HttpClient.SendAsync(request).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            return (response.StatusCode, text);
        }

        private static async Task SetupUserAndCredential(Less3TestServer server, string userId, string credentialId)
        {
            string userJson = JsonSerializer.Serialize(new
            {
                Id = userId,
                Name = "SignatureUser",
                Email = "signature@example.com"
            });
            await server.AdminPostAsync("users", userJson).ConfigureAwait(false);

            string credJson = JsonSerializer.Serialize(new
            {
                Id = credentialId,
                UserId = userId,
                Description = "Signature credential",
                AccessKey = server.AccessKey,
                SecretKey = server.SecretKey,
                IsBase64 = false
            });
            await server.AdminPostAsync("credentials", credJson).ConfigureAwait(false);
            await server.GrantTenantAdminAsync("User", userId).ConfigureAwait(false);
            await server.GrantTenantAdminAsync("Credential", credentialId).ConfigureAwait(false);
        }

        private static async Task SetupBucket(Less3TestServer server, string userId, string bucketId, string bucketName)
        {
            string bucketJson = JsonSerializer.Serialize(new
            {
                Id = bucketId,
                OwnerId = userId,
                Name = bucketName
            });
            await server.AdminPostAsync("buckets", bucketJson).ConfigureAwait(false);
        }

        #endregion
    }
}
