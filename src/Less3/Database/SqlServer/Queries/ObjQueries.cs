namespace Less3.Database.SqlServer.Queries
{
    using System;
    using Less3.Classes;

    internal static class ObjQueries
    {
        internal static string InsertQuery(Obj obj)
        {
            string expirationUtc = obj.ExpirationUtc != null
                ? "'" + obj.ExpirationUtc.Value.ToString(Sanitizer.TimestampFormat) + "'"
                : "NULL";

            return "INSERT INTO objects (id, tenant_id, bucket_id, owner_id, author_id, [key], contenttype, contentlength, version, etag, retention, blobfilename, isfolder, deletemarker, md5, createdutc, lastupdateutc, lastaccessutc, metadata, expirationutc, nullversion, partsizes) VALUES ("
                + "'" + Sanitizer.SanitizeString(obj.Id) + "', "
                + "'" + Sanitizer.SanitizeString(obj.TenantId) + "', "
                + "'" + Sanitizer.SanitizeString(obj.BucketId) + "', "
                + "'" + Sanitizer.SanitizeString(obj.OwnerId) + "', "
                + "'" + Sanitizer.SanitizeString(obj.AuthorId) + "', "
                + "N'" + Sanitizer.SanitizeString(obj.Key) + "', "
                + "N'" + Sanitizer.SanitizeString(obj.ContentType) + "', "
                + obj.ContentLength + ", "
                + obj.Version + ", "
                + "'" + Sanitizer.SanitizeString(obj.Etag) + "', "
                + "'" + obj.Retention.ToString() + "', "
                + "'" + Sanitizer.SanitizeString(obj.BlobFilename) + "', "
                + (obj.IsFolder ? 1 : 0) + ", "
                + (obj.DeleteMarker ? 1 : 0) + ", "
                + "'" + Sanitizer.SanitizeString(obj.Md5) + "', "
                + "'" + obj.CreatedUtc.ToString(Sanitizer.TimestampFormat) + "', "
                + "'" + obj.LastUpdateUtc.ToString(Sanitizer.TimestampFormat) + "', "
                + "'" + obj.LastAccessUtc.ToString(Sanitizer.TimestampFormat) + "', "
                + "N'" + Sanitizer.SanitizeString(obj.Metadata) + "', "
                + expirationUtc + ", "
                + (obj.NullVersion ? 1 : 0) + ", "
                + (obj.PartSizes != null ? "N'" + Sanitizer.SanitizeString(obj.PartSizes) + "'" : "NULL")
                + ");";
        }

        internal static string SelectLatestByKey(string key, string bucketId)
        {
            // SQL Server's '=' ignores trailing spaces, so the lengths are compared too ("a" and "a " are
            // different keys).
            return "SELECT TOP 1 * FROM objects WHERE [key] = N'" + Sanitizer.SanitizeString(key) + "' AND DATALENGTH([key]) = DATALENGTH(N'" + Sanitizer.SanitizeString(key) + "') AND bucket_id = '" + Sanitizer.SanitizeString(bucketId) + "' ORDER BY version DESC;";
        }

        internal static string SelectByKeyAndVersion(string key, long version, string bucketId)
        {
            return "SELECT TOP 1 * FROM objects WHERE [key] = N'" + Sanitizer.SanitizeString(key) + "' AND DATALENGTH([key]) = DATALENGTH(N'" + Sanitizer.SanitizeString(key) + "') AND version = " + version + " AND bucket_id = '" + Sanitizer.SanitizeString(bucketId) + "';";
        }

        internal static string SelectById(string id, string bucketId)
        {
            return "SELECT TOP 1 * FROM objects WHERE id = '" + Sanitizer.SanitizeString(id) + "' AND bucket_id = '" + Sanitizer.SanitizeString(bucketId) + "';";
        }

        internal static string SelectLatestVersion(string key, string bucketId)
        {
            return "SELECT TOP 1 version FROM objects WHERE [key] = N'" + Sanitizer.SanitizeString(key) + "' AND DATALENGTH([key]) = DATALENGTH(N'" + Sanitizer.SanitizeString(key) + "') AND bucket_id = '" + Sanitizer.SanitizeString(bucketId) + "' ORDER BY version DESC;";
        }

        internal static string UpdateQuery(Obj obj)
        {
            string expirationUtc = obj.ExpirationUtc != null
                ? "'" + obj.ExpirationUtc.Value.ToString(Sanitizer.TimestampFormat) + "'"
                : "NULL";

            return "UPDATE objects SET "
                + "id = '" + Sanitizer.SanitizeString(obj.Id) + "', "
                + "tenant_id = '" + Sanitizer.SanitizeString(obj.TenantId) + "', "
                + "bucket_id = '" + Sanitizer.SanitizeString(obj.BucketId) + "', "
                + "owner_id = '" + Sanitizer.SanitizeString(obj.OwnerId) + "', "
                + "author_id = '" + Sanitizer.SanitizeString(obj.AuthorId) + "', "
                + "[key] = N'" + Sanitizer.SanitizeString(obj.Key) + "', "
                + "contenttype = N'" + Sanitizer.SanitizeString(obj.ContentType) + "', "
                + "contentlength = " + obj.ContentLength + ", "
                + "version = " + obj.Version + ", "
                + "etag = '" + Sanitizer.SanitizeString(obj.Etag) + "', "
                + "retention = '" + obj.Retention.ToString() + "', "
                + "blobfilename = '" + Sanitizer.SanitizeString(obj.BlobFilename) + "', "
                + "isfolder = " + (obj.IsFolder ? 1 : 0) + ", "
                + "deletemarker = " + (obj.DeleteMarker ? 1 : 0) + ", "
                + "md5 = '" + Sanitizer.SanitizeString(obj.Md5) + "', "
                + "createdutc = '" + obj.CreatedUtc.ToString(Sanitizer.TimestampFormat) + "', "
                + "lastupdateutc = '" + obj.LastUpdateUtc.ToString(Sanitizer.TimestampFormat) + "', "
                + "lastaccessutc = '" + obj.LastAccessUtc.ToString(Sanitizer.TimestampFormat) + "', "
                + "metadata = N'" + Sanitizer.SanitizeString(obj.Metadata) + "', "
                + "expirationutc = " + expirationUtc + ", "
                + "nullversion = " + (obj.NullVersion ? 1 : 0) + ", "
                + "partsizes = " + (obj.PartSizes != null ? "N'" + Sanitizer.SanitizeString(obj.PartSizes) + "'" : "NULL") + " "
                + "WHERE id = '" + Sanitizer.SanitizeString(obj.Id) + "';";
        }

        internal static string DeleteById(string id)
        {
            return "DELETE FROM objects WHERE id = '" + Sanitizer.SanitizeString(id) + "';";
        }

        internal static string Enumerate(string bucketId, int startIndex, int maxResults, bool excludeDeleteMarkers, string prefix)
        {
            string query = "SELECT * FROM objects WHERE bucket_id = '" + Sanitizer.SanitizeString(bucketId) + "'";

            if (excludeDeleteMarkers)
            {
                query += " AND deletemarker = 0";
            }

            if (!String.IsNullOrEmpty(prefix))
            {
                query += " AND [key] LIKE '" + Sanitizer.SanitizeString(prefix) + "%'";
            }

            query += " ORDER BY id ASC OFFSET " + startIndex + " ROWS FETCH NEXT " + maxResults + " ROWS ONLY;";
            return query;
        }

        internal static string SelectNullVersion(string key, string bucketId)
        {
            return "SELECT TOP 1 * FROM objects WHERE [key] = N'" + Sanitizer.SanitizeString(key) + "' AND DATALENGTH([key]) = DATALENGTH(N'" + Sanitizer.SanitizeString(key) + "') AND bucket_id = '" + Sanitizer.SanitizeString(bucketId) + "' AND nullversion = 1 ORDER BY version DESC;";
        }

        internal static string EnumerateLatest(string bucketId, string prefix, string afterKey, int maxResults)
        {
            // A binary collation orders and compares keys by code unit rather than by the server's
            // (usually case-insensitive) default collation.
            string query = "SELECT TOP (" + maxResults + ") o.* FROM objects o WHERE o.bucket_id = '" + Sanitizer.SanitizeString(bucketId) + "' "
                + "AND o.version = (SELECT MAX(i.version) FROM objects i WHERE i.bucket_id = o.bucket_id AND i.[key] = o.[key] AND DATALENGTH(i.[key]) = DATALENGTH(o.[key])) "
                + "AND o.deletemarker = 0"
                + KeyFilters(prefix, afterKey, null)
                + " ORDER BY o.[key] COLLATE Latin1_General_100_BIN2 ASC, DATALENGTH(o.[key]) ASC;";
            return query;
        }

        internal static string EnumerateVersions(string bucketId, string prefix, string afterKey, long? afterVersion, int maxResults)
        {
            string query = "SELECT TOP (" + maxResults + ") o.* FROM objects o WHERE o.bucket_id = '" + Sanitizer.SanitizeString(bucketId) + "'"
                + KeyFilters(prefix, afterKey, afterVersion)
                + " ORDER BY o.[key] COLLATE Latin1_General_100_BIN2 ASC, DATALENGTH(o.[key]) ASC, o.version DESC;";
            return query;
        }

        private static string KeyFilters(string prefix, string afterKey, long? afterVersion)
        {
            // SQL Server compares strings as if the shorter one were padded with spaces, so "a" and "a " compare
            // equal. Every equality therefore also compares DATALENGTH, and ordering breaks ties by length.
            string filters = "";

            if (!String.IsNullOrEmpty(prefix))
            {
                // LEFT counts UTF-16 code units for NVARCHAR, matching String.Length; LIKE would treat
                // %, _ and [ as wildcards.
                string p = "N'" + Sanitizer.SanitizeString(prefix) + "'";
                filters += " AND o.[key] COLLATE Latin1_General_100_BIN2 >= " + p
                    + " AND LEFT(o.[key], " + prefix.Length + ") COLLATE Latin1_General_100_BIN2 = " + p
                    + " AND DATALENGTH(LEFT(o.[key], " + prefix.Length + ")) = DATALENGTH(" + p + ")";
            }

            if (afterKey != null)
            {
                string a = "N'" + Sanitizer.SanitizeString(afterKey) + "'";
                string greater = "o.[key] COLLATE Latin1_General_100_BIN2 > " + a;
                string sameText = "o.[key] COLLATE Latin1_General_100_BIN2 = " + a;

                filters += " AND (" + greater
                    + " OR (" + sameText + " AND DATALENGTH(o.[key]) > DATALENGTH(" + a + "))";

                if (afterVersion != null)
                {
                    filters += " OR (" + sameText + " AND DATALENGTH(o.[key]) = DATALENGTH(" + a + ") AND o.version < " + afterVersion.Value + ")";
                }

                filters += ")";
            }

            return filters;
        }

        internal static string GetStatistics(string bucketId)
        {
            return "SELECT COUNT(*) AS numobjects, COALESCE(SUM(contentlength), 0) AS totalbytes "
                + "FROM objects o "
                + "WHERE o.bucket_id = '" + Sanitizer.SanitizeString(bucketId) + "' "
                + "AND o.deletemarker = 0 "
                + "AND o.version = ("
                + "SELECT MAX(i.version) FROM objects i "
                + "WHERE i.bucket_id = o.bucket_id AND i.[key] = o.[key] AND i.deletemarker = 0"
                + ");";
        }
    }
}
