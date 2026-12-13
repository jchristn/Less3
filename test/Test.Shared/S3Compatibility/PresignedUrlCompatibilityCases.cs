namespace Test.Shared.S3Compatibility
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Http;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Amazon.S3;
    using Amazon.S3.Model;
    using Touchstone.Core;

    /// <summary>
    /// Presigned URLs (query-string authentication), as from <c>aws s3 presign</c>, boto3 <c>generate_presigned_url</c>,
    /// and the AWS SDKs. Previously every Signature Version 4 presigned URL was refused with 403 AccessDenied, because
    /// S3Server (before 8.2.1) read the access key only from an Authorization header.
    /// </summary>
    public static class PresignedUrlCompatibilityCases
    {
        #region Public-Methods

        /// <summary>
        /// Suite descriptor.
        /// </summary>
        public static TestSuiteDescriptor Suite()
        {
            const string suite = "S3CompatPresigned";
            return new TestSuiteDescriptor(
                suiteId: suite,
                displayName: "S3 Compatibility: Presigned URLs",
                cases: new List<TestCaseDescriptor>
                {
                    S3CompatibilitySuites.Case(suite, "V4_Get_Succeeds", "A SigV4 presigned GET returns the object", V4GetAsync),
                    S3CompatibilitySuites.Case(suite, "V4_Get_EncodedKey_Succeeds", "A SigV4 presigned GET for a key with spaces, '+' and non-ASCII characters returns the object", V4GetEncodedKeyAsync),
                    S3CompatibilitySuites.Case(suite, "V4_Put_Succeeds", "A SigV4 presigned PUT stores the object", V4PutAsync),
                    S3CompatibilitySuites.Case(suite, "V4_TamperedSignature_Rejected", "A SigV4 presigned GET with a changed signature is rejected with SignatureDoesNotMatch", V4TamperedAsync),
                    S3CompatibilitySuites.Case(suite, "V4_WrongSecret_Rejected", "A SigV4 presigned GET signed with the wrong secret is rejected with SignatureDoesNotMatch", V4WrongSecretAsync),
                    S3CompatibilitySuites.Case(suite, "V4_Expired_Rejected", "An expired SigV4 presigned GET is rejected with AccessDenied", V4ExpiredAsync),
                    S3CompatibilitySuites.Case(suite, "V4_OtherUser_NoGrant_Rejected", "A SigV4 presigned GET from a user with no grant on the bucket is rejected with AccessDenied", V4OtherUserAsync),
                    S3CompatibilitySuites.Case(suite, "V2_Rejected", "A SigV2 presigned GET is rejected with SignatureDoesNotMatch, because Less3 leaves Signature Version 2 disabled", V2RejectedAsync)
                });
        }

        #endregion

        #region Private-Methods

        private static async Task<TestBucket> SetupAsync(string prefix, string key, CancellationToken token)
        {
            Less3TestServer server = await S3CompatibilityContext.SignedServerAsync(token).ConfigureAwait(false);
            TestBucket tb = await TestBucket.CreateAsync(server, prefix, false, token).ConfigureAwait(false);
            await S3CompatibilityContext.PutAsync(tb.Client, tb.Name, key, "presigned body", token).ConfigureAwait(false);
            return tb;
        }

        private static string Presign(IAmazonS3 client, string bucket, string key, HttpVerb verb, DateTime expires)
        {
            return client.GetPreSignedURL(new GetPreSignedUrlRequest
            {
                BucketName = bucket,
                Key = key,
                Verb = verb,
                Expires = expires,
                Protocol = Protocol.HTTP
            });
        }

        private static async Task<RawResponse> SendUnsignedAsync(HttpMethod method, string url, byte[]? body, CancellationToken token)
        {
            using (HttpRequestMessage request = new HttpRequestMessage(method, url))
            {
                if (body != null) request.Content = new ByteArrayContent(body);
                return await S3CompatibilityContext.SendRequestAsync(request, token).ConfigureAwait(false);
            }
        }

        private static async Task V4GetAsync(CancellationToken token)
        {
            using TestBucket tb = await SetupAsync("pget", "dir/k.txt", token).ConfigureAwait(false);
            string url = Presign(tb.Client, tb.Name, "dir/k.txt", HttpVerb.GET, DateTime.UtcNow.AddMinutes(5));
            Check.True(url.Contains("X-Amz-Credential=", StringComparison.Ordinal), "SigV4 presigned URL");

            RawResponse raw = await SendUnsignedAsync(HttpMethod.Get, url, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, raw.Status, "presigned GET: " + raw.Text);
            Check.Equal("presigned body", raw.Text, "presigned GET body");
        }

        private static async Task V4GetEncodedKeyAsync(CancellationToken token)
        {
            const string key = "sp ace/a+b~c \u00e9.txt";
            using TestBucket tb = await SetupAsync("pgetenc", key, token).ConfigureAwait(false);
            string url = Presign(tb.Client, tb.Name, key, HttpVerb.GET, DateTime.UtcNow.AddMinutes(5));

            RawResponse raw = await SendUnsignedAsync(HttpMethod.Get, url, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, raw.Status, "presigned GET with encoded key: " + raw.Text);
            Check.Equal("presigned body", raw.Text, "presigned GET body");
        }

        private static async Task V4PutAsync(CancellationToken token)
        {
            using TestBucket tb = await SetupAsync("pput", "k.txt", token).ConfigureAwait(false);
            string url = Presign(tb.Client, tb.Name, "uploaded.txt", HttpVerb.PUT, DateTime.UtcNow.AddMinutes(5));

            RawResponse raw = await SendUnsignedAsync(HttpMethod.Put, url, Encoding.UTF8.GetBytes("uploaded by presigned PUT"), token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, raw.Status, "presigned PUT: " + raw.Text);
            Check.Equal("uploaded by presigned PUT", await S3CompatibilityContext.GetTextAsync(tb.Client, tb.Name, "uploaded.txt", null, token).ConfigureAwait(false), "stored body");
        }

        private static async Task V4TamperedAsync(CancellationToken token)
        {
            using TestBucket tb = await SetupAsync("ptamper", "k.txt", token).ConfigureAwait(false);
            string url = Presign(tb.Client, tb.Name, "k.txt", HttpVerb.GET, DateTime.UtcNow.AddMinutes(5));
            url = url.Substring(0, url.Length - 1) + (url.EndsWith("0", StringComparison.Ordinal) ? "1" : "0");

            RawResponse raw = await SendUnsignedAsync(HttpMethod.Get, url, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.Forbidden, raw.Status, "tampered presigned GET");
            Check.True(raw.Text.Contains("SignatureDoesNotMatch", StringComparison.Ordinal), "SignatureDoesNotMatch: " + raw.Text);
        }

        private static async Task V4WrongSecretAsync(CancellationToken token)
        {
            using TestBucket tb = await SetupAsync("pwrong", "k.txt", token).ConfigureAwait(false);
            using IAmazonS3 wrong = S3CompatibilityContext.Client(tb.Server, S3CompatibilityContext.DefaultAccessKey, "not-the-secret");
            string url = Presign(wrong, tb.Name, "k.txt", HttpVerb.GET, DateTime.UtcNow.AddMinutes(5));

            RawResponse raw = await SendUnsignedAsync(HttpMethod.Get, url, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.Forbidden, raw.Status, "wrong-secret presigned GET");
            Check.True(raw.Text.Contains("SignatureDoesNotMatch", StringComparison.Ordinal), "SignatureDoesNotMatch: " + raw.Text);
        }

        private static async Task V4ExpiredAsync(CancellationToken token)
        {
            using TestBucket tb = await SetupAsync("pexp", "k.txt", token).ConfigureAwait(false);
            string url = Presign(tb.Client, tb.Name, "k.txt", HttpVerb.GET, DateTime.UtcNow.AddSeconds(1));
            await Task.Delay(TimeSpan.FromSeconds(2.5), token).ConfigureAwait(false);

            RawResponse raw = await SendUnsignedAsync(HttpMethod.Get, url, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.Forbidden, raw.Status, "expired presigned GET");
            Check.True(raw.Text.Contains("AccessDenied", StringComparison.Ordinal), "AccessDenied: " + raw.Text);
        }

        private static async Task V4OtherUserAsync(CancellationToken token)
        {
            using TestBucket tb = await SetupAsync("pother", "k.txt", token).ConfigureAwait(false);
            TestPrincipal other = await S3CompatibilityContext.CreateUserAsync(tb.Server, token).ConfigureAwait(false);
            using IAmazonS3 otherClient = S3CompatibilityContext.Client(tb.Server, other.AccessKey, other.SecretKey);
            string url = Presign(otherClient, tb.Name, "k.txt", HttpVerb.GET, DateTime.UtcNow.AddMinutes(5));

            RawResponse raw = await SendUnsignedAsync(HttpMethod.Get, url, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.Forbidden, raw.Status, "presigned GET without a grant");
            Check.True(raw.Text.Contains("AccessDenied", StringComparison.Ordinal), "AccessDenied: " + raw.Text);
        }

        private static async Task V2RejectedAsync(CancellationToken token)
        {
            using TestBucket tb = await SetupAsync("pv2", "k.txt", token).ConfigureAwait(false);

            // Signed as botocore does with signature_version='s3': HMAC-SHA1 over "GET\n\n\n<expires>\n/<bucket>/<key>".
            long expires = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
            string path = "/" + tb.Name + "/k.txt";
            string stringToSign = "GET\n\n\n" + expires + "\n" + path;
            string signature;
            using (HMACSHA1 hmac = new HMACSHA1(Encoding.UTF8.GetBytes(S3CompatibilityContext.DefaultSecretKey)))
            {
                signature = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(stringToSign)));
            }

            string url = tb.Server.BaseUrl + path
                + "?AWSAccessKeyId=" + Uri.EscapeDataString(S3CompatibilityContext.DefaultAccessKey)
                + "&Expires=" + expires
                + "&Signature=" + Uri.EscapeDataString(signature);

            RawResponse raw = await SendUnsignedAsync(HttpMethod.Get, url, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.Forbidden, raw.Status, "SigV2 presigned GET");
            Check.True(raw.Text.Contains("SignatureDoesNotMatch", StringComparison.Ordinal), "SignatureDoesNotMatch: " + raw.Text);
        }

        #endregion
    }
}
