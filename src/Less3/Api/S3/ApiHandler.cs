namespace Less3.Api.S3
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;

    using S3ServerLibrary;
    using S3ServerLibrary.S3Objects;

    using SyslogLogging;

    using Less3.Classes;
    using Less3.Locking;
    using Less3.Settings;

    /// <summary>
    /// API handler.
    /// </summary>
    internal class ApiHandler
    {
#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously

        #region Public-Members

        #endregion

        #region Private-Members

        private SettingsBase _Settings;
        private LoggingModule _Logging;
        private ConfigManager _Config;
        private BucketManager _Buckets;
        private AuthManager _Auth;
        private ILockManager _LockManager;

        private ServiceHandler _ServiceHandler;
        private BucketHandler _BucketHandler;
        private ObjectHandler _ObjectHandler;

        #endregion

        #region Constructors-and-Factories
         
        internal ApiHandler(
            SettingsBase settings,
            LoggingModule logging,
            ConfigManager config,
            BucketManager buckets,
            AuthManager auth,
            ILockManager lockManager)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (logging == null) throw new ArgumentNullException(nameof(logging));
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (buckets == null) throw new ArgumentNullException(nameof(buckets));
            if (auth == null) throw new ArgumentNullException(nameof(auth));
            if (lockManager == null) throw new ArgumentNullException(nameof(lockManager));

            _Settings = settings;
            _Logging = logging;
            _Config = config;
            _Buckets = buckets;
            _Auth = auth;
            _LockManager = lockManager;

            _ServiceHandler = new ServiceHandler(_Settings, _Logging, _Config, _Buckets, _Auth);
            _BucketHandler = new BucketHandler(_Settings, _Logging, _Config, _Buckets, _Auth);
            _ObjectHandler = new ObjectHandler(_Settings, _Logging, _Config, _Buckets, _Auth, _LockManager);
        }

        #endregion

        #region Internal-Methods

        #region Service-APIs

        internal async Task<ListAllMyBucketsResult> ServiceListBuckets(S3Context ctx)
        {
            return await _ServiceHandler.ListBuckets(ctx);
        }

        internal async Task<string> ServiceExists(S3Context ctx)
        {
            return _Settings.RegionString;
        }

        internal string GetSecretKey(S3Context ctx)
        {
            if (ctx == null || ctx.Request == null || String.IsNullOrEmpty(ctx.Request.AccessKey))
                return null;

            Credential cred = _Config.GetCredentialByAccessKey(ctx.Request.AccessKey);
            return cred?.SecretKey;
        }

        internal string FindMatchingBaseDomain(string hostname)
        {
            if (String.IsNullOrEmpty(hostname)) return null;
            if (String.IsNullOrEmpty(_Settings.BaseDomain)) return null;

            // S3Server passes the Host header's hostname. The bare base domain is a path-style request
            // (as s3.amazonaws.com is), a subdomain of it names the bucket, and any other host (an IP
            // address, or another name for this server) is path-style.
            string baseDomain = _Settings.BaseDomain.TrimStart('.');
            if (hostname.Equals(baseDomain, StringComparison.OrdinalIgnoreCase)) return baseDomain;
            if (hostname.EndsWith("." + baseDomain, StringComparison.OrdinalIgnoreCase)) return baseDomain;
            return null;
        }

        #endregion

        #region Bucket-APIs

        internal async Task BucketDelete(S3Context ctx)
        {
            await _BucketHandler.Delete(ctx); 
        }

        internal async Task BucketDeleteTagging(S3Context ctx)
        {
            await _BucketHandler.DeleteTags(ctx);
        }

        internal async Task<bool> BucketExists(S3Context ctx)
        {
            return await _BucketHandler.Exists(ctx);
        }

        internal async Task<LocationConstraint> BucketReadLocation(S3Context ctx)
        {
            return await _BucketHandler.ReadLocation(ctx);
        }

        internal async Task<AccessControlPolicy> BucketReadAcl(S3Context ctx)
        {
            return await _BucketHandler.ReadAcl(ctx);
        }

        internal async Task<Tagging> BucketReadTagging(S3Context ctx)
        {
            return await _BucketHandler.ReadTags(ctx);
        }

        internal async Task<VersioningConfiguration> BucketReadVersioning(S3Context ctx)
        {
            return await _BucketHandler.ReadVersioning(ctx);
        }

        internal async Task BucketWrite(S3Context ctx)
        {
            await _BucketHandler.Write(ctx);
        }

        internal async Task BucketWriteTagging(S3Context ctx, Tagging tagging)
        {
            await _BucketHandler.WriteTagging(ctx, tagging);
        }

        internal async Task BucketWriteVersioning(S3Context ctx, VersioningConfiguration versioning)
        {  
            await _BucketHandler.WriteVersioning(ctx, versioning);
        }

        internal async Task<OwnershipControls> BucketReadOwnershipControls(S3Context ctx)
        {
            return await _BucketHandler.ReadOwnershipControls(ctx).ConfigureAwait(false);
        }

        internal async Task BucketWriteOwnershipControls(S3Context ctx, OwnershipControls controls)
        {
            await _BucketHandler.WriteOwnershipControls(ctx, controls).ConfigureAwait(false);
        }

        internal async Task BucketDeleteOwnershipControls(S3Context ctx)
        {
            await _BucketHandler.DeleteOwnershipControls(ctx).ConfigureAwait(false);
        }

        #endregion

        #region Object-APIs

        internal async Task ObjectDelete(S3Context ctx)
        {
            await _ObjectHandler.Delete(ctx);
        }

        internal async Task ObjectDeleteTagging(S3Context ctx)
        {
            await _ObjectHandler.DeleteTags(ctx);
        }

        internal async Task<ObjectMetadata> ObjectExists(S3Context ctx)
        {
            return await _ObjectHandler.Exists(ctx);
        }

        internal async Task<S3Object> ObjectRead(S3Context ctx)
        {
            return await _ObjectHandler.Read(ctx);
        }

        internal async Task<AccessControlPolicy> ObjectReadAcl(S3Context ctx)
        {
            return await _ObjectHandler.ReadAcl(ctx);
        }

        internal async Task<S3Object> ObjectReadRange(S3Context ctx)
        {
            return await _ObjectHandler.ReadRange(ctx);
        }

        internal async Task<Tagging> ObjectReadTagging(S3Context ctx)
        {
            return await _ObjectHandler.ReadTags(ctx);
        }

        internal async Task ObjectWrite(S3Context ctx)
        {
            await _ObjectHandler.Write(ctx);
        }

        internal async Task ObjectWriteTagging(S3Context ctx, Tagging tagging)
        {
            await _ObjectHandler.WriteTagging(ctx, tagging);
        }

        #endregion

        #region Multipart-Upload-APIs

        internal async Task UploadPart(S3Context ctx)
        {
            await _ObjectHandler.UploadPart(ctx);
        }

        internal async Task AbortMultipartUpload(S3Context ctx)
        {
            await _ObjectHandler.AbortMultipartUpload(ctx);
        }

        internal async Task<CompleteMultipartUploadResult> CompleteMultipartUpload(S3Context ctx, CompleteMultipartUpload upload)
        {
            return await _ObjectHandler.CompleteMultipartUpload(ctx, upload);
        }

        internal async Task<InitiateMultipartUploadResult> CreateMultipartUpload(S3Context ctx)
        {
            return await _ObjectHandler.CreateMultipartUpload(ctx);
        }

        internal async Task<ListPartsResult> ReadParts(S3Context ctx)
        {
            return await _ObjectHandler.ReadParts(ctx);
        }

        internal async Task<ListMultipartUploadsResult> ReadMultipartUploads(S3Context ctx)
        {
            return await _BucketHandler.ReadMultipartUploads(ctx);
        }

        #endregion

        #region Listing-And-Batch-APIs

        internal async Task<ListBucketResult> BucketRead(S3Context ctx)
        {
            return await _BucketHandler.ListObjects(ctx).ConfigureAwait(false);
        }

        internal async Task<ListVersionsResult> BucketReadVersions(S3Context ctx)
        {
            return await _BucketHandler.ListObjectVersions(ctx).ConfigureAwait(false);
        }

        internal async Task BucketWriteAcl(S3Context ctx, AccessControlPolicy acp)
        {
            // The policy is null for canned ACLs and x-amz-grant-* headers, which carry no body.
            ApiHelper.ValidateContentMd5(ctx);
            await _BucketHandler.WriteAcl(ctx, acp).ConfigureAwait(false);
        }

        internal async Task ObjectWriteAcl(S3Context ctx, AccessControlPolicy acp)
        {
            // The policy is null for canned ACLs and x-amz-grant-* headers, which carry no body.
            ApiHelper.ValidateContentMd5(ctx);
            await _ObjectHandler.WriteAcl(ctx, acp).ConfigureAwait(false);
        }

        internal async Task<DeleteResult> ObjectDeleteMultiple(S3Context ctx, DeleteMultiple dm)
        {
            ApiHelper.ValidateContentMd5(ctx);
            return await _ObjectHandler.DeleteMultiple(ctx, dm).ConfigureAwait(false);
        }

        internal async Task<CopyObjectResult> ObjectCopy(S3Context ctx)
        {
            return await _ObjectHandler.Copy(ctx).ConfigureAwait(false);
        }

        internal async Task<PostObjectResult> ObjectPost(S3Context ctx)
        {
            return await _ObjectHandler.Post(ctx).ConfigureAwait(false);
        }

        internal async Task<CopyPartResult> UploadPartCopy(S3Context ctx)
        {
            return await _ObjectHandler.UploadPartCopy(ctx).ConfigureAwait(false);
        }

        #endregion

        #endregion

#pragma warning restore CS1998 // Async method lacks 'await' operators and will run synchronously
    }
}
