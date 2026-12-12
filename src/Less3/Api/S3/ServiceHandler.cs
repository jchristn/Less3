namespace Less3.Api.S3
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;

    using SyslogLogging;
    using S3ServerLibrary;
    using S3ServerLibrary.S3Objects;

    using Less3.Classes;
    using Less3.Helpers;
    using Less3.Settings;

    /// <summary>
    /// Service APIs.
    /// </summary>
    public class ServiceHandler
    {
#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously

        #region Public-Members

        #endregion

        #region Private-Members

        private SettingsBase _Settings = null;
        private LoggingModule _Logging = null;
        private ConfigManager _Config = null;
        private BucketManager _Buckets = null;
        private AuthManager _Auth = null;

        #endregion

        #region Constructors-and-Factories

        internal ServiceHandler(
            SettingsBase settings,
            LoggingModule logging, 
            ConfigManager config,
            BucketManager buckets,
            AuthManager auth)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (logging == null) throw new ArgumentNullException(nameof(logging));
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (buckets == null) throw new ArgumentNullException(nameof(buckets));
            if (auth == null) throw new ArgumentNullException(nameof(auth)); 

            _Settings = settings;
            _Logging = logging;
            _Config = config;
            _Buckets = buckets;
            _Auth = auth; 
        }

        #endregion

        #region Internal-Methods

        internal async Task<ListAllMyBucketsResult> ListBuckets(S3Context ctx)
        {
            string header = "[" + ctx.Http.Request.Source.IpAddress + ":" + ctx.Http.Request.Source.Port + " " + ctx.Request.RequestType.ToString() + "] ";

            RequestMetadata md = ApiHelper.GetRequestMetadata(ctx);
            if (md == null)
            {
                _Logging.Warn(header + "unable to retrieve metadata");
                throw new S3Exception(new Error(ErrorCode.InternalError));
            }

            if (md.Authentication != AuthenticationResult.Authenticated)
            {
                _Logging.Warn(header + "requestor not authenticated");
                throw new S3Exception(new Error(ErrorCode.AccessDenied));
            }

            RequestValidator.ValidateAuthorization(md, _Logging, header);

            List<Classes.Bucket> buckets = _Buckets.GetTenantBuckets(md.TenantId) ?? new List<Classes.Bucket>();
            Tenant tenant = _Config.GetTenantById(md.TenantId);

            // ListBuckets paging and filtering (prefix, bucket-region, max-buckets, continuation-token), in
            // bucket name order as Amazon S3 returns them. S3Server has already rejected an invalid max-buckets.
            string prefix = ctx.Request.Prefix;
            string region = ctx.Request.BucketRegion;
            string after = DecodeContinuationToken(ctx.Request.ContinuationToken, header);

            List<Classes.Bucket> matching = buckets
                .Where(b => b != null && !String.IsNullOrEmpty(b.Name))
                .Where(b => String.IsNullOrEmpty(prefix) || b.Name.StartsWith(prefix, StringComparison.Ordinal))
                .Where(b => String.IsNullOrEmpty(region) || String.Equals(BucketRegion(b), region, StringComparison.Ordinal))
                .Where(b => after == null || String.CompareOrdinal(b.Name, after) > 0)
                .OrderBy(b => b.Name, StringComparer.Ordinal)
                .ToList();

            int? maxBuckets = ctx.Request.MaxBuckets;
            bool truncated = maxBuckets != null && matching.Count > maxBuckets.Value;
            if (truncated) matching = matching.Take(maxBuckets.Value).ToList();

            ListAllMyBucketsResult listBucketsResult = new ListAllMyBucketsResult();
            listBucketsResult.Owner = new S3ServerLibrary.S3Objects.Owner();
            listBucketsResult.Owner.DisplayName = tenant != null ? tenant.Name : md.TenantId;
            listBucketsResult.Owner.ID = md.TenantId;

            listBucketsResult.Buckets = new Buckets();
            listBucketsResult.Buckets.BucketList = new List<S3ServerLibrary.S3Objects.Bucket>();

            foreach (Classes.Bucket curr in matching)
            {
                S3ServerLibrary.S3Objects.Bucket b = new S3ServerLibrary.S3Objects.Bucket();
                b.Name = curr.Name;
                b.CreationDate = curr.CreatedUtc;
                b.BucketRegion = BucketRegion(curr);
                listBucketsResult.Buckets.BucketList.Add(b);
            }

            if (!String.IsNullOrEmpty(prefix)) listBucketsResult.Prefix = prefix;
            if (truncated && matching.Count > 0) listBucketsResult.ContinuationToken = EncodeContinuationToken(matching[matching.Count - 1].Name);

            return listBucketsResult;
        }

        #endregion

        #region Private-Methods

        private string BucketRegion(Classes.Bucket bucket)
        {
            return !String.IsNullOrEmpty(bucket.RegionString) ? bucket.RegionString : _Settings.RegionString;
        }

        /// <summary>
        /// The continuation token is opaque to clients: the base64url form of the last bucket name returned.
        /// </summary>
        internal static string EncodeContinuationToken(string lastBucketName)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes("less3:" + lastBucketName)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private string DecodeContinuationToken(string token, string header)
        {
            if (token == null) return null;

            try
            {
                string base64 = token.Replace('-', '+').Replace('_', '/');
                switch (base64.Length % 4)
                {
                    case 2: base64 += "=="; break;
                    case 3: base64 += "="; break;
                    case 1: throw new FormatException();
                }

                string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(base64));
                if (decoded.StartsWith("less3:", StringComparison.Ordinal) && decoded.Length > 6) return decoded.Substring(6);
            }
            catch (FormatException)
            {
            }

            _Logging.Warn(header + "invalid ListBuckets continuation token");
            Error error = new Error(ErrorCode.InvalidArgument);
            error.Message = "The continuation token provided is incorrect";
            error.ArgumentName = "continuation-token";
            error.ArgumentValue = token;
            throw new S3Exception(error);
        }

        #endregion

#pragma warning restore CS1998 // Async method lacks 'await' operators and will run synchronously
    }
}
