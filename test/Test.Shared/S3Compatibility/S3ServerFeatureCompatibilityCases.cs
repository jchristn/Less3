namespace Test.Shared.S3Compatibility
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Net.Sockets;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Xml.Linq;
    using Amazon.S3;
    using Amazon.S3.Model;
    using Touchstone.Core;

    /// <summary>
    /// Behaviors Less3 gains from S3Server 8.2, each matching Amazon S3: chunked request bodies, ListBuckets paging,
    /// part reads (partNumber), bucket ownership controls, routing of unsupported subresources, Host-header virtual
    /// hosting, and browser-based POST uploads.
    /// </summary>
    public static class S3ServerFeatureCompatibilityCases
    {
        #region Private-Members

        private const string Region = "us-west-1";
        private const string Eleven = "hello world";
        private const int FivePlusMiB = 5 * 1024 * 1024;

        // POST uploads are sent without following redirects, so a 303 from success_action_redirect is seen as sent.
        private static readonly HttpClient _NoRedirect = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };

        #endregion

        #region Public-Methods

        /// <summary>
        /// Suite descriptor.
        /// </summary>
        public static TestSuiteDescriptor Suite()
        {
            const string suite = "S3CompatFeatures";
            return new TestSuiteDescriptor(
                suiteId: suite,
                displayName: "S3 Compatibility: chunked bodies, ListBuckets paging, part reads, ownership controls, routing, POST uploads",
                cases: new List<TestCaseDescriptor>
                {
                    S3CompatibilitySuites.Case(suite, "Chunked_HttpBodyStoredWithoutFraming", "A Transfer-Encoding: chunked PUT stores the body without its chunk framing", ChunkedHttpBodyAsync),
                    S3CompatibilitySuites.Case(suite, "Chunked_AwsChunkedInsideHttpChunked", "An aws-chunked body with a trailing checksum sent inside HTTP chunking stores the decoded payload", AwsChunkedInsideHttpChunkedAsync),
                    S3CompatibilitySuites.Case(suite, "Chunked_TruncatedBody_IncompleteBody", "A chunked body that ends early is answered 400 IncompleteBody and stores nothing", ChunkedTruncatedAsync),
                    S3CompatibilitySuites.Case(suite, "ListBuckets_Paging", "ListBuckets pages with max-buckets and continuation-token, in name order, with Prefix and BucketRegion", ListBucketsPagingAsync),
                    S3CompatibilitySuites.Case(suite, "ListBuckets_InvalidArguments", "ListBuckets rejects an invalid max-buckets or continuation token with 400 InvalidArgument", ListBucketsInvalidAsync),
                    S3CompatibilitySuites.Case(suite, "PartNumber_SinglePartObject", "partNumber=1 of a single-part object is 206 with the whole object; partNumber=2 is 416 InvalidPartNumber", PartNumberSinglePartAsync),
                    S3CompatibilitySuites.Case(suite, "PartNumber_MultipartObject", "partNumber reads one part of a multipart object, with x-amz-mp-parts-count, for GET and HEAD", PartNumberMultipartAsync),
                    S3CompatibilitySuites.Case(suite, "PartNumber_WithRange_InvalidRequest", "partNumber together with Range is 400 InvalidRequest", PartNumberWithRangeAsync),
                    S3CompatibilitySuites.Case(suite, "OwnershipControls_Lifecycle", "Ownership controls: 404 when unset, set and read back, BucketOwnerEnforced refused, deleted", OwnershipControlsLifecycleAsync),
                    S3CompatibilitySuites.Case(suite, "OwnershipControls_BucketOwnerPreferred", "BucketOwnerPreferred gives the bucket owner objects written with bucket-owner-full-control", OwnershipControlsPreferredAsync),
                    S3CompatibilitySuites.Case(suite, "OwnershipControls_CreateBucketHeader", "CreateBucket with x-amz-object-ownership sets the ownership controls; an invalid value creates nothing", OwnershipControlsCreateBucketAsync),
                    S3CompatibilitySuites.Case(suite, "Routing_UnsupportedSubresources", "Unsupported subresources are 501 or 405 and never act as the plain bucket operation", UnsupportedSubresourcesAsync),
                    S3CompatibilitySuites.Case(suite, "Routing_BucketSubresourceOnObjectUrl", "A bucket subresource on an object URL is the bucket operation and leaves the object alone", BucketSubresourceOnObjectUrlAsync),
                    S3CompatibilitySuites.Case(suite, "VirtualHost_FromHostHeader", "The bucket comes from the Host header; the bare base domain and IP addresses are path-style", VirtualHostAsync),
                    S3CompatibilitySuites.Case(suite, "PostObject_SignedUpload", "A SigV4-signed POST form stores the file with its fields; 201, 204 and 303 responses follow the form", PostObjectSignedAsync),
                    S3CompatibilitySuites.Case(suite, "Acl_GranteeXsiType", "GetObjectAcl writes each Grantee with xmlns:xsi and xsi:type, as Amazon S3 does", AclGranteeXsiTypeAsync),
                    S3CompatibilitySuites.Case(suite, "Acl_SdkGranteeApplied", "A PutObjectAcl body from the AWS SDK for .NET (<xsi:Grantee>) grants the named user", AclSdkGranteeAppliedAsync),
                    S3CompatibilitySuites.Case(suite, "PostObject_TooLargeProposedSize", "A POST file over content-length-range is 400 EntityTooLarge with ProposedSize and MaxSizeAllowed", PostObjectTooLargeProposedSizeAsync),
                    S3CompatibilitySuites.Case(suite, "PostObject_FilenameBaseNameInEveryField", "${filename} is the base name of a browser's C:\\fakepath path, replaced in the key and in stored fields", PostObjectFilenameAsync),
                    S3CompatibilitySuites.Case(suite, "PostObject_Rejected", "POST uploads violating the policy, with a bad signature, too large, or not multipart are refused and store nothing", PostObjectRejectedAsync),
                    S3CompatibilitySuites.Case(suite, "PostObject_Authorization", "A POST upload signed by a user without write access to the bucket is 403", PostObjectAuthorizationAsync)
                });
        }

        #endregion

        #region Private-Methods

        #region Chunked-Bodies

        private static async Task ChunkedHttpBodyAsync(CancellationToken token)
        {
            using TestBucket tb = await TestBucket.CreateAsync("fchunk", false, token).ConfigureAwait(false);
            byte[] payload = Encoding.UTF8.GetBytes("hello chunked, " + new string('x', 70000));

            using (HttpRequestMessage request = tb.Server.CreateS3Request(HttpMethod.Put, "/" + tb.Name + "/chunked.txt", S3CompatibilityContext.DefaultAccessKey))
            {
                request.Headers.TransferEncodingChunked = true;
                request.Content = new StreamContent(new UnknownLengthStream(payload));
                RawResponse put = await S3CompatibilityContext.SendRequestAsync(request, token).ConfigureAwait(false);
                Check.Equal(HttpStatusCode.OK, put.Status, "chunked PUT status: " + put.Text);
                Check.Equal("\"" + Convert.ToHexString(MD5.HashData(payload)).ToLowerInvariant() + "\"", put.Header("ETag"), "ETag is the MD5 of the body without framing");
            }

            RawResponse get = await S3CompatibilityContext.SendAsync(tb.Server, HttpMethod.Get, "/" + tb.Name + "/chunked.txt", null, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, get.Status, "GET status");
            Check.True(get.Body.AsSpan().SequenceEqual(payload), "stored body equals the payload (no chunk framing)");
        }

        private static async Task AwsChunkedInsideHttpChunkedAsync(CancellationToken token)
        {
            using TestBucket tb = await TestBucket.CreateAsync("fawschunk", false, token).ConfigureAwait(false);
            byte[] payload = Encoding.UTF8.GetBytes("aws chunked payload");
            string checksum = Convert.ToBase64String(Crc32(payload));

            // STREAMING-UNSIGNED-PAYLOAD-TRAILER framing, as the AWS SDK for JavaScript v3 sends a stream Body.
            string framed = payload.Length.ToString("x") + "\r\n" + Encoding.UTF8.GetString(payload) + "\r\n"
                + "0\r\n"
                + "x-amz-checksum-crc32:" + checksum + "\r\n"
                + "\r\n";

            using (HttpRequestMessage request = tb.Server.CreateS3Request(HttpMethod.Put, "/" + tb.Name + "/aws.txt", S3CompatibilityContext.DefaultAccessKey))
            {
                request.Headers.TransferEncodingChunked = true;
                request.Headers.TryAddWithoutValidation("x-amz-content-sha256", "STREAMING-UNSIGNED-PAYLOAD-TRAILER");
                request.Headers.TryAddWithoutValidation("x-amz-decoded-content-length", payload.Length.ToString());
                request.Headers.TryAddWithoutValidation("x-amz-trailer", "x-amz-checksum-crc32");
                request.Content = new StreamContent(new UnknownLengthStream(Encoding.UTF8.GetBytes(framed)));
                request.Content.Headers.TryAddWithoutValidation("Content-Encoding", "aws-chunked");
                request.Content.Headers.TryAddWithoutValidation("Content-Type", "text/plain");
                RawResponse put = await S3CompatibilityContext.SendRequestAsync(request, token).ConfigureAwait(false);
                Check.Equal(HttpStatusCode.OK, put.Status, "aws-chunked PUT status: " + put.Text);
            }

            RawResponse get = await S3CompatibilityContext.SendAsync(tb.Server, HttpMethod.Get, "/" + tb.Name + "/aws.txt", null, null, token).ConfigureAwait(false);
            Check.Equal("aws chunked payload", get.Text, "stored body is the decoded payload");
            Check.True(get.Header("Content-Encoding") == null, "aws-chunked is not stored as the object's Content-Encoding");
        }

        private static async Task ChunkedTruncatedAsync(CancellationToken token)
        {
            using TestBucket tb = await TestBucket.CreateAsync("ftrunc", false, token).ConfigureAwait(false);

            string head = "PUT /" + tb.Name + "/truncated.txt HTTP/1.1\r\n"
                + "Host: 127.0.0.1:" + tb.Server.Port + "\r\n"
                + "Authorization: " + AuthorizationFor(tb.Server) + "\r\n"
                + "Transfer-Encoding: chunked\r\n"
                + "\r\n"
                + "a\r\nabc";

            string response;
            using (TcpClient client = new TcpClient())
            {
                await client.ConnectAsync(IPAddress.Loopback, tb.Server.Port, token).ConfigureAwait(false);
                NetworkStream stream = client.GetStream();
                byte[] bytes = Encoding.ASCII.GetBytes(head);
                await stream.WriteAsync(bytes, 0, bytes.Length, token).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
                client.Client.Shutdown(SocketShutdown.Send);

                using (MemoryStream ms = new MemoryStream())
                using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(30));
                    byte[] buffer = new byte[4096];
                    try
                    {
                        int read;
                        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) > 0)
                        {
                            ms.Write(buffer, 0, read);
                            if (Encoding.ASCII.GetString(ms.ToArray()).Contains("</Error>")) break;
                        }
                    }
                    catch (IOException)
                    {
                    }

                    response = Encoding.ASCII.GetString(ms.ToArray());
                }
            }

            Check.True(response.StartsWith("HTTP/1.1 400", StringComparison.Ordinal), "truncated chunked body answered 400, got: " + FirstLine(response));
            Check.Contains(response, "<Code>IncompleteBody</Code>", "IncompleteBody error code");

            await S3CompatibilityContext.ExpectErrorAsync(() => tb.Client.GetObjectMetadataAsync(tb.Name, "truncated.txt", token), HttpStatusCode.NotFound, "nothing stored").ConfigureAwait(false);
        }

        #endregion

        #region ListBuckets

        private static async Task ListBucketsPagingAsync(CancellationToken token)
        {
            Less3TestServer server = await S3CompatibilityContext.ServerAsync(token).ConfigureAwait(false);
            string prefix = "fpage" + Guid.NewGuid().ToString("N").Substring(0, 8) + "-";
            List<string> names = new List<string> { prefix + "c", prefix + "a", prefix + "b" };

            using IAmazonS3 client = S3CompatibilityContext.Client(server);
            foreach (string name in names) await client.PutBucketAsync(new PutBucketRequest { BucketName = name }, token).ConfigureAwait(false);

            try
            {
                RawResponse first = await S3CompatibilityContext.SendAsync(server, HttpMethod.Get, "/?max-buckets=2&prefix=" + prefix, null, null, token).ConfigureAwait(false);
                Check.Equal(HttpStatusCode.OK, first.Status, "first page status");
                XDocument firstXml = XDocument.Parse(first.Text);
                List<string> firstNames = Elements(firstXml, "Bucket").Select(b => Child(b, "Name")).ToList();
                Check.SequenceEqual(new List<string> { prefix + "a", prefix + "b" }, firstNames, "first page in name order");
                Check.True(Elements(firstXml, "Bucket").All(b => Child(b, "BucketRegion") == Region), "every bucket carries its BucketRegion");
                Check.Equal(prefix, Element(firstXml, "Prefix"), "Prefix echoed");
                string continuation = Element(firstXml, "ContinuationToken");
                Check.True(!String.IsNullOrEmpty(continuation), "ContinuationToken present while more buckets remain");

                RawResponse second = await S3CompatibilityContext.SendAsync(server, HttpMethod.Get, "/?max-buckets=2&prefix=" + prefix + "&continuation-token=" + Uri.EscapeDataString(continuation!), null, null, token).ConfigureAwait(false);
                XDocument secondXml = XDocument.Parse(second.Text);
                Check.SequenceEqual(new List<string> { prefix + "c" }, Elements(secondXml, "Bucket").Select(b => Child(b, "Name")).ToList(), "second page");
                Check.True(Element(secondXml, "ContinuationToken") == null, "no ContinuationToken on the last page");

                RawResponse all = await S3CompatibilityContext.SendAsync(server, HttpMethod.Get, "/?prefix=" + prefix, null, null, token).ConfigureAwait(false);
                XDocument allXml = XDocument.Parse(all.Text);
                Check.Equal(3, Elements(allXml, "Bucket").Count(), "without max-buckets every matching bucket is returned");
                Check.True(Element(allXml, "ContinuationToken") == null, "no ContinuationToken without max-buckets");

                RawResponse otherRegion = await S3CompatibilityContext.SendAsync(server, HttpMethod.Get, "/?prefix=" + prefix + "&bucket-region=eu-central-1", null, null, token).ConfigureAwait(false);
                Check.Equal(0, Elements(XDocument.Parse(otherRegion.Text), "Bucket").Count(), "bucket-region filters by region");

                RawResponse sameRegion = await S3CompatibilityContext.SendAsync(server, HttpMethod.Get, "/?prefix=" + prefix + "&bucket-region=" + Region, null, null, token).ConfigureAwait(false);
                Check.Equal(3, Elements(XDocument.Parse(sameRegion.Text), "Bucket").Count(), "bucket-region matching the buckets' region");

                ListBucketsResponse sdk = await client.ListBucketsAsync(new ListBucketsRequest { Prefix = prefix, MaxBuckets = 1 }, token).ConfigureAwait(false);
                Check.Equal(1, sdk.Buckets.Count, "AWS SDK reads a page");
                Check.True(!String.IsNullOrEmpty(sdk.ContinuationToken), "AWS SDK reads the continuation token");
            }
            finally
            {
                foreach (string name in names)
                {
                    try { await client.DeleteBucketAsync(name, token).ConfigureAwait(false); } catch { }
                }
            }
        }

        private static async Task ListBucketsInvalidAsync(CancellationToken token)
        {
            Less3TestServer server = await S3CompatibilityContext.ServerAsync(token).ConfigureAwait(false);

            foreach (string value in new[] { "0", "10001", "abc" })
            {
                RawResponse r = await S3CompatibilityContext.SendAsync(server, HttpMethod.Get, "/?max-buckets=" + value, null, null, token).ConfigureAwait(false);
                Check.Equal(HttpStatusCode.BadRequest, r.Status, "max-buckets=" + value);
                Check.Contains(r.Text, "<Code>InvalidArgument</Code>", "max-buckets=" + value + " code");
            }

            RawResponse bad = await S3CompatibilityContext.SendAsync(server, HttpMethod.Get, "/?continuation-token=not-a-token!", null, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.BadRequest, bad.Status, "invalid continuation token");
            Check.Contains(bad.Text, "<Code>InvalidArgument</Code>", "invalid continuation token code");
        }

        #endregion

        #region Part-Reads

        private static async Task PartNumberSinglePartAsync(CancellationToken token)
        {
            using TestBucket tb = await TestBucket.CreateAsync("fpart1", false, token).ConfigureAwait(false);
            await S3CompatibilityContext.PutAsync(tb.Client, tb.Name, "eleven.txt", Eleven, token).ConfigureAwait(false);
            await S3CompatibilityContext.PutAsync(tb.Client, tb.Name, "empty.txt", "", token).ConfigureAwait(false);

            RawResponse r = await SendAsync(tb, HttpMethod.Get, "/eleven.txt?partNumber=1", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.PartialContent, r.Status, "partNumber=1 status");
            Check.Equal("bytes 0-10/11", r.Header("Content-Range"), "Content-Range");
            Check.True(r.Header("x-amz-mp-parts-count") == null, "no parts count for a single-part object");
            Check.Equal(Eleven, r.Text, "body");

            RawResponse past = await SendAsync(tb, HttpMethod.Get, "/eleven.txt?partNumber=2", null, token).ConfigureAwait(false);
            Check.Equal((HttpStatusCode)416, past.Status, "partNumber=2 status");
            Check.Contains(past.Text, "<Code>InvalidPartNumber</Code>", "InvalidPartNumber");
            Check.Contains(past.Text, "<PartNumberRequested>2</PartNumberRequested>", "PartNumberRequested");
            Check.Contains(past.Text, "<ActualPartCount>1</ActualPartCount>", "ActualPartCount");

            RawResponse head = await SendAsync(tb, HttpMethod.Head, "/eleven.txt?partNumber=2", null, token).ConfigureAwait(false);
            Check.Equal((HttpStatusCode)416, head.Status, "HEAD partNumber=2 status");
            Check.Equal(0, head.Body.Length, "HEAD error has no body");

            RawResponse empty = await SendAsync(tb, HttpMethod.Get, "/empty.txt?partNumber=1", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, empty.Status, "partNumber=1 of an empty object is 200");
            Check.True(empty.Header("Content-Range") == null, "no Content-Range for an empty object");
        }

        private static async Task PartNumberMultipartAsync(CancellationToken token)
        {
            using TestBucket tb = await TestBucket.CreateAsync("fpartmp", false, token).ConfigureAwait(false);
            byte[] part1 = Enumerable.Repeat((byte)'a', FivePlusMiB).ToArray();
            byte[] part2 = Encoding.ASCII.GetBytes("tail");
            string key = "multi.bin";

            InitiateMultipartUploadResponse init = await tb.Client.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = tb.Name, Key = key }, token).ConfigureAwait(false);
            List<PartETag> etags = new List<PartETag>();
            int number = 1;
            foreach (byte[] part in new[] { part1, part2 })
            {
                UploadPartResponse up = await tb.Client.UploadPartAsync(new UploadPartRequest
                {
                    BucketName = tb.Name,
                    Key = key,
                    UploadId = init.UploadId,
                    PartNumber = number,
                    InputStream = new MemoryStream(part)
                }, token).ConfigureAwait(false);
                etags.Add(new PartETag(number, up.ETag));
                number++;
            }

            await tb.Client.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
            {
                BucketName = tb.Name,
                Key = key,
                UploadId = init.UploadId,
                PartETags = etags
            }, token).ConfigureAwait(false);

            long total = part1.Length + part2.Length;

            RawResponse second = await SendAsync(tb, HttpMethod.Get, "/" + key + "?partNumber=2", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.PartialContent, second.Status, "part 2 status");
            Check.Equal("tail", second.Text, "part 2 body");
            Check.Equal("bytes " + part1.Length + "-" + (total - 1) + "/" + total, second.Header("Content-Range"), "part 2 Content-Range");
            Check.Equal("2", second.Header("x-amz-mp-parts-count"), "parts count");
            Check.True((second.Header("ETag") ?? "").EndsWith("-2\"", StringComparison.Ordinal), "the whole object's multipart ETag");

            RawResponse headFirst = await SendAsync(tb, HttpMethod.Head, "/" + key + "?partNumber=1", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.PartialContent, headFirst.Status, "HEAD part 1 status");
            Check.Equal(part1.Length.ToString(), headFirst.Header("Content-Length"), "HEAD part 1 length");
            Check.Equal("bytes 0-" + (part1.Length - 1) + "/" + total, headFirst.Header("Content-Range"), "HEAD part 1 Content-Range");
            Check.Equal("2", headFirst.Header("x-amz-mp-parts-count"), "HEAD parts count");

            RawResponse third = await SendAsync(tb, HttpMethod.Get, "/" + key + "?partNumber=3", null, token).ConfigureAwait(false);
            Check.Equal((HttpStatusCode)416, third.Status, "part 3 status");
            Check.Contains(third.Text, "<ActualPartCount>2</ActualPartCount>", "ActualPartCount");

            GetObjectResponse sdk = await tb.Client.GetObjectAsync(new GetObjectRequest { BucketName = tb.Name, Key = key, PartNumber = 2 }, token).ConfigureAwait(false);
            using (StreamReader reader = new StreamReader(sdk.ResponseStream))
            {
                Check.Equal("tail", await reader.ReadToEndAsync(token).ConfigureAwait(false), "AWS SDK part read");
            }

            Check.Equal(2, sdk.PartsCount ?? 0, "AWS SDK reads the parts count");
        }

        private static async Task PartNumberWithRangeAsync(CancellationToken token)
        {
            using TestBucket tb = await TestBucket.CreateAsync("fpartrange", false, token).ConfigureAwait(false);
            await S3CompatibilityContext.PutAsync(tb.Client, tb.Name, "eleven.txt", Eleven, token).ConfigureAwait(false);

            RawResponse r = await SendAsync(tb, HttpMethod.Get, "/eleven.txt?partNumber=1", new Dictionary<string, string> { { "Range", "bytes=0-1" } }, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.BadRequest, r.Status, "status");
            Check.Contains(r.Text, "<Code>InvalidRequest</Code>", "InvalidRequest");
            Check.Contains(r.Text, "Cannot specify both Range header and partNumber query parameter", "message");
        }

        #endregion

        #region Ownership-Controls

        private static async Task OwnershipControlsLifecycleAsync(CancellationToken token)
        {
            using TestBucket tb = await TestBucket.CreateAsync("fowner", false, token).ConfigureAwait(false);

            RawResponse none = await SendAsync(tb, HttpMethod.Get, "?ownershipControls", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.NotFound, none.Status, "unset ownership controls");
            Check.Contains(none.Text, "<Code>OwnershipControlsNotFoundError</Code>", "OwnershipControlsNotFoundError");

            RawResponse put = await SendBodyAsync(tb, HttpMethod.Put, "?ownershipControls", OwnershipXml("BucketOwnerPreferred"), token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, put.Status, "put BucketOwnerPreferred: " + put.Text);

            RawResponse get = await SendAsync(tb, HttpMethod.Get, "?ownershipControls", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, get.Status, "get status");
            Check.Contains(get.Text, "<ObjectOwnership>BucketOwnerPreferred</ObjectOwnership>", "value read back");

            GetBucketOwnershipControlsResponse sdk = await tb.Client.GetBucketOwnershipControlsAsync(new GetBucketOwnershipControlsRequest { BucketName = tb.Name }, token).ConfigureAwait(false);
            Check.Equal("BucketOwnerPreferred", sdk.OwnershipControls.Rules[0].ObjectOwnership.Value, "AWS SDK reads the setting");

            RawResponse enforced = await SendBodyAsync(tb, HttpMethod.Put, "?ownershipControls", OwnershipXml("BucketOwnerEnforced"), token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.NotImplemented, enforced.Status, "BucketOwnerEnforced is not supported");

            RawResponse invalid = await SendBodyAsync(tb, HttpMethod.Put, "?ownershipControls", OwnershipXml("Nobody"), token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.BadRequest, invalid.Status, "unknown ObjectOwnership value");

            get = await SendAsync(tb, HttpMethod.Get, "?ownershipControls", null, token).ConfigureAwait(false);
            Check.Contains(get.Text, "<ObjectOwnership>BucketOwnerPreferred</ObjectOwnership>", "refused writes leave the setting");

            await tb.Client.PutBucketOwnershipControlsAsync(new PutBucketOwnershipControlsRequest
            {
                BucketName = tb.Name,
                OwnershipControls = new OwnershipControls { Rules = new List<OwnershipControlsRule> { new OwnershipControlsRule { ObjectOwnership = ObjectOwnership.ObjectWriter } } }
            }, token).ConfigureAwait(false);
            get = await SendAsync(tb, HttpMethod.Get, "?ownershipControls", null, token).ConfigureAwait(false);
            Check.Contains(get.Text, "<ObjectOwnership>ObjectWriter</ObjectOwnership>", "AWS SDK write");

            RawResponse delete = await SendAsync(tb, HttpMethod.Delete, "?ownershipControls", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.NoContent, delete.Status, "delete status");

            none = await SendAsync(tb, HttpMethod.Get, "?ownershipControls", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.NotFound, none.Status, "deleted ownership controls");

            RawResponse head = await SendAsync(tb, HttpMethod.Head, "", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, head.Status, "DELETE ?ownershipControls does not delete the bucket");
        }

        private static async Task OwnershipControlsPreferredAsync(CancellationToken token)
        {
            Less3TestServer server = await S3CompatibilityContext.ServerAsync(token).ConfigureAwait(false);
            TestPrincipal owner = await S3CompatibilityContext.CreateUserAsync(server, true, token).ConfigureAwait(false);
            TestPrincipal writer = await S3CompatibilityContext.CreateUserAsync(server, token).ConfigureAwait(false);

            using IAmazonS3 ownerClient = S3CompatibilityContext.Client(server, owner.AccessKey, owner.SecretKey);
            string bucket = await S3CompatibilityContext.NewBucketAsync(ownerClient, "fownerpref", false, token).ConfigureAwait(false);
            await ownerClient.PutACLAsync(new PutACLRequest { BucketName = bucket, CannedACL = S3CannedACL.PublicReadWrite }, token).ConfigureAwait(false);

            using IAmazonS3 writerClient = S3CompatibilityContext.Client(server, writer.AccessKey, writer.SecretKey);

            // Without ownership controls the writer owns the object, even with bucket-owner-full-control.
            await writerClient.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "before.txt", ContentBody = "x", CannedACL = S3CannedACL.BucketOwnerFullControl }, token).ConfigureAwait(false);
            GetACLResponse before = await writerClient.GetACLAsync(new GetACLRequest { BucketName = bucket, Key = "before.txt" }, token).ConfigureAwait(false);
            Check.Equal(writer.UserId, before.AccessControlList.Owner.Id, "writer owns the object without ownership controls");

            await ownerClient.PutBucketOwnershipControlsAsync(new PutBucketOwnershipControlsRequest
            {
                BucketName = bucket,
                OwnershipControls = new OwnershipControls { Rules = new List<OwnershipControlsRule> { new OwnershipControlsRule { ObjectOwnership = ObjectOwnership.BucketOwnerPreferred } } }
            }, token).ConfigureAwait(false);

            await writerClient.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "delivered.txt", ContentBody = "x", CannedACL = S3CannedACL.BucketOwnerFullControl }, token).ConfigureAwait(false);
            GetACLResponse delivered = await ownerClient.GetACLAsync(new GetACLRequest { BucketName = bucket, Key = "delivered.txt" }, token).ConfigureAwait(false);
            Check.Equal(owner.UserId, delivered.AccessControlList.Owner.Id, "bucket owner owns an object written with bucket-owner-full-control");

            await writerClient.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "plain.txt", ContentBody = "x" }, token).ConfigureAwait(false);
            GetACLResponse plain = await writerClient.GetACLAsync(new GetACLRequest { BucketName = bucket, Key = "plain.txt" }, token).ConfigureAwait(false);
            Check.Equal(writer.UserId, plain.AccessControlList.Owner.Id, "writer still owns an object written without that ACL");
        }

        private static async Task OwnershipControlsCreateBucketAsync(CancellationToken token)
        {
            Less3TestServer server = await S3CompatibilityContext.ServerAsync(token).ConfigureAwait(false);
            string name = "fownercb-" + Guid.NewGuid().ToString("N").Substring(0, 10);

            RawResponse create = await S3CompatibilityContext.SendAsync(server, HttpMethod.Put, "/" + name,
                new Dictionary<string, string> { { "x-amz-object-ownership", "BucketOwnerPreferred" } }, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, create.Status, "create with x-amz-object-ownership");

            RawResponse get = await S3CompatibilityContext.SendAsync(server, HttpMethod.Get, "/" + name + "?ownershipControls", null, null, token).ConfigureAwait(false);
            Check.Contains(get.Text, "<ObjectOwnership>BucketOwnerPreferred</ObjectOwnership>", "set at creation");

            string bad = "fownercbx-" + Guid.NewGuid().ToString("N").Substring(0, 10);
            RawResponse refused = await S3CompatibilityContext.SendAsync(server, HttpMethod.Put, "/" + bad,
                new Dictionary<string, string> { { "x-amz-object-ownership", "Whoever" } }, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.BadRequest, refused.Status, "invalid x-amz-object-ownership");
            RawResponse head = await S3CompatibilityContext.SendAsync(server, HttpMethod.Head, "/" + bad, null, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.NotFound, head.Status, "no bucket created");

            using IAmazonS3 client = S3CompatibilityContext.Client(server);
            await client.DeleteBucketAsync(name, token).ConfigureAwait(false);
        }

        #endregion

        #region Routing

        private static async Task UnsupportedSubresourcesAsync(CancellationToken token)
        {
            using TestBucket tb = await TestBucket.CreateAsync("froute", false, token).ConfigureAwait(false);
            await S3CompatibilityContext.PutAsync(tb.Client, tb.Name, "k", Eleven, token).ConfigureAwait(false);

            RawResponse cors = await SendAsync(tb, HttpMethod.Delete, "?cors", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.NotImplemented, cors.Status, "DELETE ?cors is not implemented");
            RawResponse bucketHead = await SendAsync(tb, HttpMethod.Head, "", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, bucketHead.Status, "DELETE ?cors did not delete the bucket");

            RawResponse policy = await SendAsync(tb, HttpMethod.Get, "?policy", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.NotImplemented, policy.Status, "GET ?policy is not a listing");

            RawResponse restore = await SendBodyAsync(tb, HttpMethod.Put, "/k?restore", "<RestoreRequest/>", token).ConfigureAwait(false);
            Check.True(restore.Status == HttpStatusCode.NotImplemented || restore.Status == HttpStatusCode.MethodNotAllowed, "PUT ?restore is not a PutObject, got " + (int)restore.Status);
            Check.Equal(Eleven, await S3CompatibilityContext.GetTextAsync(tb.Client, tb.Name, "k", null, token).ConfigureAwait(false), "object unchanged");

            RawResponse multiDelete = await SendAsync(tb, HttpMethod.Get, "?delete", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.MethodNotAllowed, multiDelete.Status, "GET ?delete");
            Check.Contains(multiDelete.Text, "<Method>GET</Method>", "Method");
            Check.Contains(multiDelete.Text, "<ResourceType>MULTI_OBJECT_DELETE</ResourceType>", "ResourceType");

            RawResponse unknownParam = await SendAsync(tb, HttpMethod.Get, "?foo", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, unknownParam.Status, "an unknown parameter is still a listing");
            Check.Contains(unknownParam.Text, "<ListBucketResult", "listing");
        }

        private static async Task BucketSubresourceOnObjectUrlAsync(CancellationToken token)
        {
            using TestBucket tb = await TestBucket.CreateAsync("fsubobj", false, token).ConfigureAwait(false);
            await S3CompatibilityContext.PutAsync(tb.Client, tb.Name, "k", Eleven, token).ConfigureAwait(false);

            RawResponse versioning = await SendAsync(tb, HttpMethod.Get, "/k?versioning", null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, versioning.Status, "GET object?versioning");
            Check.Contains(versioning.Text, "<VersioningConfiguration", "the bucket's versioning configuration");

            RawResponse website = await SendAsync(tb, HttpMethod.Delete, "/k?website", null, token).ConfigureAwait(false);
            Check.True(website.Status != HttpStatusCode.NoContent || website.Header("x-amz-delete-marker") == null, "DELETE object?website is not DeleteObject");
            Check.Equal(Eleven, await S3CompatibilityContext.GetTextAsync(tb.Client, tb.Name, "k", null, token).ConfigureAwait(false), "object left alone");
        }

        private static async Task VirtualHostAsync(CancellationToken token)
        {
            using Less3TestServer server = new Less3TestServer(baseDomain: "localhost");
            await server.StartAsync(token).ConfigureAwait(false);

            using IAmazonS3 client = S3CompatibilityContext.Client(server);
            string bucket = await S3CompatibilityContext.NewBucketAsync(client, "fvhost", false, token).ConfigureAwait(false);
            await S3CompatibilityContext.PutAsync(client, bucket, "k.txt", Eleven, token).ConfigureAwait(false);

            RawResponse hosted = await SendWithHostAsync(server, HttpMethod.Get, "/k.txt", bucket + ".localhost:" + server.Port, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, hosted.Status, "virtual-hosted GET");
            Check.Equal(Eleven, hosted.Text, "virtual-hosted object");

            RawResponse listing = await SendWithHostAsync(server, HttpMethod.Get, "/?list-type=2", bucket + ".localhost:" + server.Port, token).ConfigureAwait(false);
            Check.Contains(listing.Text, "<Name>" + bucket + "</Name>", "virtual-hosted listing names the bucket");

            RawResponse bare = await SendWithHostAsync(server, HttpMethod.Get, "/", "localhost:" + server.Port, token).ConfigureAwait(false);
            Check.Contains(bare.Text, "<ListAllMyBucketsResult", "the bare base domain is path-style: GET / is ListBuckets");

            RawResponse pathStyle = await SendWithHostAsync(server, HttpMethod.Get, "/" + bucket + "/k.txt", "localhost:" + server.Port, token).ConfigureAwait(false);
            Check.Equal(Eleven, pathStyle.Text, "path-style on the bare base domain");

            RawResponse ip = await SendWithHostAsync(server, HttpMethod.Get, "/" + bucket + "/k.txt", "127.0.0.1:" + server.Port, token).ConfigureAwait(false);
            Check.Equal(Eleven, ip.Text, "path-style on an IP address");

            RawResponse other = await SendWithHostAsync(server, HttpMethod.Get, "/" + bucket + "/k.txt", "storage.example.net:" + server.Port, token).ConfigureAwait(false);
            Check.Equal(Eleven, other.Text, "path-style on a host outside the base domain");
        }

        #endregion

        #region POST-Uploads

        private static async Task PostObjectSignedAsync(CancellationToken token)
        {
            Less3TestServer server = await S3CompatibilityContext.SignedServerAsync(token).ConfigureAwait(false);
            using IAmazonS3 client = S3CompatibilityContext.Client(server);
            string bucket = await S3CompatibilityContext.NewBucketAsync(client, "fpost", false, token).ConfigureAwait(false);

            byte[] file = Encoding.UTF8.GetBytes("posted from a browser");

            List<KeyValuePair<string, string>> fields = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("key", "uploads/${filename}"),
                new KeyValuePair<string, string>("Content-Type", "text/plain"),
                new KeyValuePair<string, string>("x-amz-meta-origin", "form"),
                new KeyValuePair<string, string>("success_action_status", "201")
            };
            List<object> conditions = new List<object>
            {
                new Dictionary<string, string> { { "bucket", bucket } },
                new[] { "starts-with", "$key", "uploads/" },
                new Dictionary<string, string> { { "Content-Type", "text/plain" } },
                new Dictionary<string, string> { { "x-amz-meta-origin", "form" } },
                new Dictionary<string, string> { { "success_action_status", "201" } },
                new object[] { "content-length-range", 1, 1024 }
            };

            RawResponse created = await PostFormAsync(server, bucket, S3CompatibilityContext.DefaultAccessKey, S3CompatibilityContext.DefaultSecretKey, fields, conditions, "note.txt", file, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.Created, created.Status, "201 from success_action_status: " + created.Text);
            Check.Contains(created.Text, "<Key>uploads/note.txt</Key>", "PostResponse Key with ${filename} replaced");
            Check.Contains(created.Text, "<Bucket>" + bucket + "</Bucket>", "PostResponse Bucket");
            string etag = "\"" + Convert.ToHexString(MD5.HashData(file)).ToLowerInvariant() + "\"";
            Check.Equal(etag, created.Header("ETag"), "ETag header");

            GetObjectResponse get = await client.GetObjectAsync(bucket, "uploads/note.txt", token).ConfigureAwait(false);
            using (StreamReader reader = new StreamReader(get.ResponseStream))
            {
                Check.Equal("posted from a browser", await reader.ReadToEndAsync(token).ConfigureAwait(false), "stored file");
            }

            Check.Equal("text/plain", get.Headers.ContentType, "Content-Type field stored");
            Check.Equal("form", get.Metadata["x-amz-meta-origin"], "x-amz-meta-* field stored");

            List<KeyValuePair<string, string>> plainFields = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("key", "uploads/plain.txt") };
            List<object> plainConditions = new List<object> { new Dictionary<string, string> { { "bucket", bucket } }, new[] { "starts-with", "$key", "uploads/" } };
            RawResponse noContent = await PostFormAsync(server, bucket, S3CompatibilityContext.DefaultAccessKey, S3CompatibilityContext.DefaultSecretKey, plainFields, plainConditions, "plain.txt", file, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.NoContent, noContent.Status, "204 without success_action_status");
            Check.True(!String.IsNullOrEmpty(noContent.Header("Location")), "Location header");

            List<KeyValuePair<string, string>> redirectFields = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("key", "uploads/redirect.txt"),
                new KeyValuePair<string, string>("success_action_redirect", "https://example.com/done")
            };
            List<object> redirectConditions = new List<object>
            {
                new Dictionary<string, string> { { "bucket", bucket } },
                new[] { "starts-with", "$key", "uploads/" },
                new Dictionary<string, string> { { "success_action_redirect", "https://example.com/done" } }
            };
            RawResponse redirect = await PostFormAsync(server, bucket, S3CompatibilityContext.DefaultAccessKey, S3CompatibilityContext.DefaultSecretKey, redirectFields, redirectConditions, "r.txt", file, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.SeeOther, redirect.Status, "303 from success_action_redirect");
            Check.Contains(redirect.Header("Location"), "https://example.com/done?bucket=" + bucket, "redirect Location");

            GetObjectMetadataResponse redirected = await client.GetObjectMetadataAsync(bucket, "uploads/redirect.txt", token).ConfigureAwait(false);
            Check.Equal(file.Length, redirected.ContentLength, "redirected upload stored");
        }

        private static async Task AclGranteeXsiTypeAsync(CancellationToken token)
        {
            Less3TestServer server = await S3CompatibilityContext.ServerAsync(token).ConfigureAwait(false);
            using IAmazonS3 client = S3CompatibilityContext.Client(server);
            string bucket = await S3CompatibilityContext.NewBucketAsync(client, "aclxsi", false, token).ConfigureAwait(false);
            await S3CompatibilityContext.PutAsync(client, bucket, "k", "acl", token).ConfigureAwait(false);
            GetACLResponse current = await client.GetACLAsync(new GetACLRequest { BucketName = bucket, Key = "k" }, token).ConfigureAwait(false);
            RawResponse put = await S3CompatibilityContext.SendAsync(server, HttpMethod.Put, "/" + bucket + "/k?acl",
                new Dictionary<string, string> { { "x-amz-grant-full-control", "id=\"" + current.AccessControlList.Owner.Id + "\"" } }, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, put.Status, "grant: " + put.Text);

            RawResponse raw = await S3CompatibilityContext.SendAsync(server, HttpMethod.Get, "/" + bucket + "/k?acl", null, null, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.OK, raw.Status, "status: " + raw.Text);
            Check.Contains(raw.Text, "<Grantee xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:type=\"CanonicalUser\">", "xsi:type on the grantee");
            Check.True(!raw.Text.Contains("p4:"), "no generated namespace prefix");
        }

        private static async Task AclSdkGranteeAppliedAsync(CancellationToken token)
        {
            Less3TestServer server = await S3CompatibilityContext.ServerAsync(token).ConfigureAwait(false);
            using IAmazonS3 client = S3CompatibilityContext.Client(server);
            string bucket = await S3CompatibilityContext.NewBucketAsync(client, "aclsdk", false, token).ConfigureAwait(false);
            await S3CompatibilityContext.PutAsync(client, bucket, "k", "acl", token).ConfigureAwait(false);
            TestPrincipal reader = await S3CompatibilityContext.CreateUserAsync(server, token).ConfigureAwait(false);

            GetACLResponse current = await client.GetACLAsync(new GetACLRequest { BucketName = bucket, Key = "k" }, token).ConfigureAwait(false);
            S3AccessControlList acl = new S3AccessControlList { Owner = current.AccessControlList.Owner };
            acl.AddGrant(new S3Grantee { CanonicalUser = current.AccessControlList.Owner.Id }, S3Permission.FULL_CONTROL);
            acl.AddGrant(new S3Grantee { CanonicalUser = reader.UserId }, S3Permission.READ);
            await client.PutACLAsync(new PutACLRequest { BucketName = bucket, Key = "k", AccessControlList = acl }, token).ConfigureAwait(false);

            GetACLResponse after = await client.GetACLAsync(new GetACLRequest { BucketName = bucket, Key = "k" }, token).ConfigureAwait(false);
            Check.True(after.AccessControlList.Grants.Any(g => g.Grantee != null && g.Grantee.CanonicalUser == reader.UserId && g.Permission == S3Permission.READ), "the SDK's grant to the user is stored");
        }

        private static async Task PostObjectTooLargeProposedSizeAsync(CancellationToken token)
        {
            Less3TestServer server = await S3CompatibilityContext.SignedServerAsync(token).ConfigureAwait(false);
            using IAmazonS3 client = S3CompatibilityContext.Client(server);
            string bucket = await S3CompatibilityContext.NewBucketAsync(client, "posttl", false, token).ConfigureAwait(false);

            byte[] file = new byte[64];
            List<KeyValuePair<string, string>> fields = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("key", "big.bin")
            };
            List<object> conditions = new List<object>
            {
                new Dictionary<string, string> { { "bucket", bucket } },
                new Dictionary<string, string> { { "key", "big.bin" } },
                new object[] { "content-length-range", 1, 10 }
            };

            RawResponse r = await PostFormAsync(server, bucket, S3CompatibilityContext.DefaultAccessKey, S3CompatibilityContext.DefaultSecretKey, fields, conditions, "big.bin", file, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.BadRequest, r.Status, "400: " + r.Text);
            Check.Contains(r.Text, "<Code>EntityTooLarge</Code><Message>Your proposed upload exceeds the maximum allowed size</Message><ProposedSize>64</ProposedSize><MaxSizeAllowed>10</MaxSizeAllowed>", "Amazon S3's error and sizes");
            await S3CompatibilityContext.ExpectErrorAsync(() => client.GetObjectMetadataAsync(bucket, "big.bin", token), HttpStatusCode.NotFound, "nothing stored").ConfigureAwait(false);
        }

        private static async Task PostObjectFilenameAsync(CancellationToken token)
        {
            Less3TestServer server = await S3CompatibilityContext.SignedServerAsync(token).ConfigureAwait(false);
            using IAmazonS3 client = S3CompatibilityContext.Client(server);
            string bucket = await S3CompatibilityContext.NewBucketAsync(client, "fpname", false, token).ConfigureAwait(false);

            byte[] file = Encoding.UTF8.GetBytes("chosen in a browser");
            List<KeyValuePair<string, string>> fields = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("key", "uploads/${filename}"),
                new KeyValuePair<string, string>("x-amz-meta-source", "picked ${filename}")
            };

            // Amazon S3 checks the conditions after ${filename} substitution.
            List<object> conditions = new List<object>
            {
                new Dictionary<string, string> { { "bucket", bucket } },
                new Dictionary<string, string> { { "key", "uploads/picked.txt" } },
                new[] { "eq", "$x-amz-meta-source", "picked picked.txt" }
            };

            RawResponse r = await PostFormAsync(server, bucket, S3CompatibilityContext.DefaultAccessKey, S3CompatibilityContext.DefaultSecretKey, fields, conditions, "C:\\fakepath\\picked.txt", file, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.NoContent, r.Status, "204: " + r.Text);

            GetObjectMetadataResponse stored = await client.GetObjectMetadataAsync(bucket, "uploads/picked.txt", token).ConfigureAwait(false);
            Check.Equal(file.Length, stored.ContentLength, "stored under the base name");
            Check.Equal("picked picked.txt", stored.Metadata["x-amz-meta-source"], "${filename} replaced in a metadata field");
        }

        private static async Task PostObjectRejectedAsync(CancellationToken token)
        {
            Less3TestServer server = await S3CompatibilityContext.SignedServerAsync(token).ConfigureAwait(false);
            using IAmazonS3 client = S3CompatibilityContext.Client(server);
            string bucket = await S3CompatibilityContext.NewBucketAsync(client, "fpostbad", false, token).ConfigureAwait(false);
            byte[] file = Encoding.UTF8.GetBytes("rejected");

            List<object> conditions = new List<object>
            {
                new Dictionary<string, string> { { "bucket", bucket } },
                new[] { "starts-with", "$key", "uploads/" },
                new object[] { "content-length-range", 1, 4 }
            };

            // A key outside the policy's starts-with condition.
            RawResponse outside = await PostFormAsync(server, bucket, S3CompatibilityContext.DefaultAccessKey, S3CompatibilityContext.DefaultSecretKey,
                new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("key", "elsewhere/a.txt") }, conditions, "a.txt", Encoding.UTF8.GetBytes("ok"), token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.Forbidden, outside.Status, "key outside the policy");
            Check.Contains(outside.Text, "Invalid according to Policy", "policy message");

            // A field the policy does not name.
            RawResponse extra = await PostFormAsync(server, bucket, S3CompatibilityContext.DefaultAccessKey, S3CompatibilityContext.DefaultSecretKey,
                new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("key", "uploads/b.txt"), new KeyValuePair<string, string>("x-amz-meta-sneaky", "1") }, conditions, "b.txt", Encoding.UTF8.GetBytes("ok"), token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.Forbidden, extra.Status, "extra field");

            // A file larger than content-length-range allows.
            RawResponse large = await PostFormAsync(server, bucket, S3CompatibilityContext.DefaultAccessKey, S3CompatibilityContext.DefaultSecretKey,
                new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("key", "uploads/c.txt") }, conditions, "c.txt", file, token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.BadRequest, large.Status, "file over content-length-range");
            Check.Contains(large.Text, "<Code>EntityTooLarge</Code>", "EntityTooLarge");

            // A signature made with the wrong secret.
            RawResponse forged = await PostFormAsync(server, bucket, S3CompatibilityContext.DefaultAccessKey, "wrong-secret",
                new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("key", "uploads/d.txt") }, conditions, "d.txt", Encoding.UTF8.GetBytes("ok"), token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.Forbidden, forged.Status, "forged signature");
            Check.Contains(forged.Text, "<Code>SignatureDoesNotMatch</Code>", "SignatureDoesNotMatch");

            // An unsigned form.
            RawResponse unsigned = await PostRawFormAsync(server, bucket,
                new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("key", "uploads/e.txt") }, "e.txt", Encoding.UTF8.GetBytes("ok"), token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.Forbidden, unsigned.Status, "unsigned form");

            // A POST to the bucket that is not a form.
            using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, server.BaseUrl + "/" + bucket))
            {
                request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes("not a form"));
                request.Content.Headers.TryAddWithoutValidation("Content-Type", "text/plain");
                RawResponse notForm = await S3CompatibilityContext.SendRequestAsync(request, token).ConfigureAwait(false);
                Check.Equal(HttpStatusCode.PreconditionFailed, notForm.Status, "non-multipart POST /bucket is 412, as Amazon S3 answers");
            }

            foreach (string key in new[] { "elsewhere/a.txt", "uploads/b.txt", "uploads/c.txt", "uploads/d.txt", "uploads/e.txt" })
            {
                await S3CompatibilityContext.ExpectErrorAsync(() => client.GetObjectMetadataAsync(bucket, key, token), HttpStatusCode.NotFound, key + " not stored").ConfigureAwait(false);
            }
        }

        private static async Task PostObjectAuthorizationAsync(CancellationToken token)
        {
            Less3TestServer server = await S3CompatibilityContext.SignedServerAsync(token).ConfigureAwait(false);
            using IAmazonS3 client = S3CompatibilityContext.Client(server);
            string bucket = await S3CompatibilityContext.NewBucketAsync(client, "fpostauth", false, token).ConfigureAwait(false);
            TestPrincipal stranger = await S3CompatibilityContext.CreateUserAsync(server, token).ConfigureAwait(false);

            List<object> conditions = new List<object> { new Dictionary<string, string> { { "bucket", bucket } }, new[] { "starts-with", "$key", "" } };
            RawResponse denied = await PostFormAsync(server, bucket, stranger.AccessKey, stranger.SecretKey,
                new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("key", "intruder.txt") }, conditions, "i.txt", Encoding.UTF8.GetBytes("x"), token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.Forbidden, denied.Status, "user without write access");
            Check.Contains(denied.Text, "<Code>AccessDenied</Code>", "AccessDenied");
            await S3CompatibilityContext.ExpectErrorAsync(() => client.GetObjectMetadataAsync(bucket, "intruder.txt", token), HttpStatusCode.NotFound, "nothing stored").ConfigureAwait(false);

            // Granted write on the bucket, the same user's upload succeeds.
            await client.PutACLAsync(new PutACLRequest { BucketName = bucket, CannedACL = S3CannedACL.PublicReadWrite }, token).ConfigureAwait(false);
            RawResponse allowed = await PostFormAsync(server, bucket, stranger.AccessKey, stranger.SecretKey,
                new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("key", "guest.txt") }, conditions, "g.txt", Encoding.UTF8.GetBytes("x"), token).ConfigureAwait(false);
            Check.Equal(HttpStatusCode.NoContent, allowed.Status, "user with write access: " + allowed.Text);
        }

        #endregion

        #region Helpers

        private static async Task<RawResponse> SendAsync(TestBucket tb, HttpMethod method, string pathAndQuery, Dictionary<string, string>? headers, CancellationToken token)
        {
            return await S3CompatibilityContext.SendAsync(tb.Server, method, "/" + tb.Name + pathAndQuery, headers, null, token).ConfigureAwait(false);
        }

        private static async Task<RawResponse> SendBodyAsync(TestBucket tb, HttpMethod method, string pathAndQuery, string body, CancellationToken token)
        {
            return await S3CompatibilityContext.SendAsync(tb.Server, method, "/" + tb.Name + pathAndQuery, null, Encoding.UTF8.GetBytes(body), token).ConfigureAwait(false);
        }

        private static async Task<RawResponse> SendWithHostAsync(Less3TestServer server, HttpMethod method, string pathAndQuery, string host, CancellationToken token)
        {
            using (HttpRequestMessage request = server.CreateS3Request(method, pathAndQuery, S3CompatibilityContext.DefaultAccessKey))
            {
                request.Headers.Host = host;
                return await S3CompatibilityContext.SendRequestAsync(request, token).ConfigureAwait(false);
            }
        }

        private static string OwnershipXml(string value)
        {
            return "<OwnershipControls xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"><Rule><ObjectOwnership>" + value + "</ObjectOwnership></Rule></OwnershipControls>";
        }

        private static string AuthorizationFor(Less3TestServer server)
        {
            using (HttpRequestMessage probe = server.CreateS3Request(HttpMethod.Get, "/", S3CompatibilityContext.DefaultAccessKey))
            {
                return String.Join(", ", probe.Headers.GetValues("Authorization"));
            }
        }

        private static string FirstLine(string response)
        {
            int newline = response.IndexOf('\r');
            return newline < 0 ? response : response.Substring(0, newline);
        }

        private static IEnumerable<XElement> Elements(XDocument doc, string localName)
        {
            return doc.Descendants().Where(e => e.Name.LocalName == localName);
        }

        private static string? Element(XDocument doc, string localName)
        {
            return Elements(doc, localName).FirstOrDefault()?.Value;
        }

        private static string? Child(XElement element, string localName)
        {
            return element.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value;
        }

        /// <summary>
        /// Send a browser-style POST upload signed with Signature Version 4 over the given policy conditions. The
        /// signing fields (x-amz-algorithm, x-amz-credential, x-amz-date) are added to the form and to the policy.
        /// </summary>
        private static async Task<RawResponse> PostFormAsync(
            Less3TestServer server,
            string bucket,
            string accessKey,
            string secretKey,
            List<KeyValuePair<string, string>> fields,
            List<object> conditions,
            string fileName,
            byte[] file,
            CancellationToken token)
        {
            DateTime now = DateTime.UtcNow;
            string date = now.ToString("yyyyMMdd");
            string amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'");
            string credential = accessKey + "/" + date + "/" + Region + "/s3/aws4_request";

            List<object> allConditions = new List<object>(conditions)
            {
                new Dictionary<string, string> { { "x-amz-algorithm", "AWS4-HMAC-SHA256" } },
                new Dictionary<string, string> { { "x-amz-credential", credential } },
                new Dictionary<string, string> { { "x-amz-date", amzDate } }
            };

            string policyJson = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
            {
                { "expiration", now.AddMinutes(10).ToString("yyyy-MM-dd'T'HH:mm:ss'.000Z'") },
                { "conditions", allConditions }
            });
            string policy = Convert.ToBase64String(Encoding.UTF8.GetBytes(policyJson));

            byte[] key = Hmac(Encoding.UTF8.GetBytes("AWS4" + secretKey), date);
            key = Hmac(key, Region);
            key = Hmac(key, "s3");
            key = Hmac(key, "aws4_request");
            string signature = Convert.ToHexString(Hmac(key, policy)).ToLowerInvariant();

            List<KeyValuePair<string, string>> form = new List<KeyValuePair<string, string>>(fields)
            {
                new KeyValuePair<string, string>("x-amz-algorithm", "AWS4-HMAC-SHA256"),
                new KeyValuePair<string, string>("x-amz-credential", credential),
                new KeyValuePair<string, string>("x-amz-date", amzDate),
                new KeyValuePair<string, string>("policy", policy),
                new KeyValuePair<string, string>("x-amz-signature", signature)
            };

            return await PostRawFormAsync(server, bucket, form, fileName, file, token).ConfigureAwait(false);
        }

        private static async Task<RawResponse> PostRawFormAsync(Less3TestServer server, string bucket, List<KeyValuePair<string, string>> fields, string fileName, byte[] file, CancellationToken token)
        {
            string boundary = "----less3form" + Guid.NewGuid().ToString("N");
            using (MemoryStream body = new MemoryStream())
            {
                foreach (KeyValuePair<string, string> field in fields)
                {
                    WriteAscii(body, "--" + boundary + "\r\n");
                    WriteAscii(body, "Content-Disposition: form-data; name=\"" + field.Key + "\"\r\n\r\n");
                    byte[] value = Encoding.UTF8.GetBytes(field.Value);
                    body.Write(value, 0, value.Length);
                    WriteAscii(body, "\r\n");
                }

                WriteAscii(body, "--" + boundary + "\r\n");
                WriteAscii(body, "Content-Disposition: form-data; name=\"file\"; filename=\"" + fileName + "\"\r\n");
                WriteAscii(body, "Content-Type: application/octet-stream\r\n\r\n");
                body.Write(file, 0, file.Length);
                WriteAscii(body, "\r\n--" + boundary + "--\r\n");

                using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, server.BaseUrl + "/" + bucket))
                {
                    request.Content = new ByteArrayContent(body.ToArray());
                    request.Content.Headers.TryAddWithoutValidation("Content-Type", "multipart/form-data; boundary=" + boundary);
                    using (HttpResponseMessage response = await _NoRedirect.SendAsync(request, token).ConfigureAwait(false))
                    {
                        RawResponse raw = new RawResponse();
                        raw.Status = response.StatusCode;
                        raw.Body = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
                        foreach (KeyValuePair<string, IEnumerable<string>> header in response.Headers.Concat(response.Content.Headers))
                            raw.Headers[header.Key] = String.Join(", ", header.Value);
                        return raw;
                    }
                }
            }
        }

        private static void WriteAscii(Stream stream, string value)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(value);
            stream.Write(bytes, 0, bytes.Length);
        }

        private static byte[] Hmac(byte[] key, string data)
        {
            using (HMACSHA256 hmac = new HMACSHA256(key))
            {
                return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
            }
        }

        private static byte[] Crc32(byte[] data)
        {
            uint crc = 0xFFFFFFFF;
            foreach (byte b in data)
            {
                crc ^= b;
                for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }

            crc ^= 0xFFFFFFFF;
            return new[] { (byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc };
        }

        /// <summary>
        /// A stream that does not report its length, so HttpClient sends it with Transfer-Encoding: chunked.
        /// </summary>
        private sealed class UnknownLengthStream : Stream
        {
            private readonly MemoryStream _Inner;

            public UnknownLengthStream(byte[] data)
            {
                _Inner = new MemoryStream(data, false);
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => _Inner.Read(buffer, offset, Math.Min(count, 8192));
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }

        #endregion

        #endregion
    }
}
