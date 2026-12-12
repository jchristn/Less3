// Bucket API types and interfaces

/** S3 object ownership values Less3 supports (BucketOwnerEnforced is not, because Less3 authorizes with ACLs). */
export type BucketObjectOwnership = 'ObjectWriter' | 'BucketOwnerPreferred';

export interface Bucket {
  Name: string;
  CreationDate: string;
  Id?: string;
  CreatedUtc?: string;
  ObjectOwnership?: BucketObjectOwnership | null;
  [key: string]: any;
}

export type BucketListResponse = Bucket[];
export type BucketResponse = Bucket;

export interface CreateBucketRequest {
  Name: string;
}

export interface UpdateBucketRequest {
  Id: string;
  Name?: string;
  StorageType?: string;
  DiskDirectory?: string;
  EnableVersioning?: boolean;
  EnablePublicWrite?: boolean;
  EnablePublicRead?: boolean;
  ObjectOwnership?: BucketObjectOwnership | null;
  [key: string]: any;
}

export interface DeleteBucketParams {
  id: string;
  bucketName: string;
}

export interface DeleteBucketResponse {
  success: boolean;
}

export interface GetBucketsParams {
  search?: string;
}

export interface ListBucketObjectsParams {
  bucketId: string;
}

export interface DownloadBucketObjectParams {
  bucketId: string;
  objectKey: string;
}

export interface DownloadBucketObjectResponse {
  content: string;
  contentType: string;
}

export interface WriteBucketObjectParams {
  bucketId: string;
  objectKey: string;
  content: string;
  contentType?: string;
}

export interface WriteBucketObjectResponse {
  success: boolean;
}

export interface UploadBucketObjectParams {
  bucketId: string;
  objectKey: string;
  file: File;
}

export interface UploadBucketObjectResponse {
  success: boolean;
}

export interface DeleteBucketObjectParams {
  bucketId: string;
  objectKey: string;
}

export interface DeleteBucketObjectResponse {
  success: boolean;
}

export interface BucketTag {
  Key: string;
  Value: string;
}

export interface BucketTagging {
  TagSet: {
    Tag: BucketTag | BucketTag[];
  };
}

export interface WriteBucketTagsParams {
  bucketName: string;
  tags: BucketTag[];
}

export interface WriteBucketTagsResponse {
  success: boolean;
}

export interface GetBucketTagsParams {
  bucketName: string;
}

export interface GetBucketTagsResponse {
  tags: BucketTag[];
}

export interface DeleteBucketTagsParams {
  bucketName: string;
}

export interface DeleteBucketTagsResponse {
  success: boolean;
}

export interface WriteObjectTagsParams {
  bucketId: string;
  objectKey: string;
  tags: BucketTag[];
}

export interface WriteObjectTagsResponse {
  success: boolean;
}

export interface GetObjectTagsParams {
  bucketId: string;
  objectKey: string;
}

export interface GetObjectTagsResponse {
  tags: BucketTag[];
}

export interface DeleteObjectTagsParams {
  bucketId: string;
  objectKey: string;
}

export interface DeleteObjectTagsResponse {
  success: boolean;
}

export interface ACLOwner {
  ID: string;
  DisplayName: string;
}

export interface ACLGrantee {
  ID: string;
  DisplayName: string;
  Type: string;
  URI?: string | null;
  EmailAddress?: string | null;
}

export interface ACLGrant {
  Grantee: ACLGrantee;
  Permission: string;
}

export interface BucketACL {
  Owner: ACLOwner;
  AccessControlList: {
    Grant: ACLGrant | ACLGrant[];
  };
}

export interface WriteBucketACLParams {
  bucketName: string;
  owner: ACLOwner;
  grants: ACLGrant[];
}

export interface WriteBucketACLResponse {
  success: boolean;
}

export interface GetBucketACLParams {
  bucketName: string;
}

export interface GetBucketACLResponse {
  acl: BucketACL;
}

export interface WriteObjectACLParams {
  bucketId: string;
  objectKey: string;
  owner: ACLOwner;
  grants: ACLGrant[];
}

export interface WriteObjectACLResponse {
  success: boolean;
}

export interface GetObjectACLParams {
  bucketId: string;
  objectKey: string;
}

export interface GetObjectACLResponse {
  acl: BucketACL;
}

export interface GetBucketOwnershipControlsParams {
  bucketName: string;
}

export interface GetBucketOwnershipControlsResponse {
  /** Null when the bucket has no ownership controls (objects are owned by their writer). */
  objectOwnership: string | null;
}

export interface WriteBucketOwnershipControlsParams {
  bucketName: string;
  objectOwnership: BucketObjectOwnership;
}

export interface WriteBucketOwnershipControlsResponse {
  success: boolean;
}

export interface DeleteBucketOwnershipControlsParams {
  bucketName: string;
}

export interface DeleteBucketOwnershipControlsResponse {
  success: boolean;
}
