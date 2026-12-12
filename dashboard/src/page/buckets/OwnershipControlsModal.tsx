'use client';
import React, { useEffect, useState } from 'react';
import Less3Button from '#/components/base/button/Button';
import Less3Modal from '#/components/base/modal/Modal';
import Less3Select from '#/components/base/select/Select';
import Less3Flex from '#/components/base/flex/Flex';
import Less3Text from '#/components/base/typograpghy/Text';
import {
  useGetBucketOwnershipControlsQuery,
  useWriteBucketOwnershipControlsMutation,
  useDeleteBucketOwnershipControlsMutation,
  type BucketObjectOwnership,
} from '#/store/slice/bucketsSlice';
import { message } from '#/utils/message';

export const OBJECT_OWNERSHIP_OPTIONS: Array<{ label: string; value: BucketObjectOwnership }> = [
  { label: 'ObjectWriter (the writer owns each object)', value: 'ObjectWriter' },
  {
    label: 'BucketOwnerPreferred (the bucket owner owns objects written with bucket-owner-full-control)',
    value: 'BucketOwnerPreferred',
  },
];

export const describeObjectOwnership = (value: string | null | undefined): string =>
  value ? value : 'Not set (object writer owns objects)';

interface OwnershipControlsModalProps {
  bucketName: string | null;
  open: boolean;
  onClose: () => void;
}

const errorText = (error: any, fallback: string): string =>
  error?.data?.data || error?.data?.message || (typeof error?.data === 'string' ? error.data : '') || error?.message || fallback;

const OwnershipControlsModal: React.FC<OwnershipControlsModalProps> = ({ bucketName, open, onClose }) => {
  const [selected, setSelected] = useState<BucketObjectOwnership | undefined>(undefined);
  const { data, isLoading, isFetching, isError, error } = useGetBucketOwnershipControlsQuery(
    { bucketName: bucketName || '' },
    { skip: !open || !bucketName, refetchOnMountOrArgChange: true }
  );
  const [writeOwnership, { isLoading: isWriting }] = useWriteBucketOwnershipControlsMutation();
  const [deleteOwnership, { isLoading: isDeleting }] = useDeleteBucketOwnershipControlsMutation();

  const current = data?.objectOwnership ?? null;

  useEffect(() => {
    if (open) setSelected((current as BucketObjectOwnership | null) || undefined);
  }, [open, current]);

  const handleSave = async () => {
    if (!bucketName || !selected) return;
    try {
      await writeOwnership({ bucketName, objectOwnership: selected }).unwrap();
      message.success('Object ownership set to ' + selected);
      onClose();
    } catch (err) {
      message.error(errorText(err, 'Failed to write bucket ownership controls'));
    }
  };

  const handleRemove = async () => {
    if (!bucketName) return;
    try {
      await deleteOwnership({ bucketName }).unwrap();
      message.success('Object ownership setting removed');
      onClose();
    } catch (err) {
      message.error(errorText(err, 'Failed to delete bucket ownership controls'));
    }
  };

  return (
    <Less3Modal
      title={`Object Ownership${bucketName ? ` - ${bucketName}` : ''}`}
      open={open}
      onCancel={onClose}
      footer={[
        <Less3Button key="remove" danger onClick={handleRemove} loading={isDeleting} disabled={!current}>
          Remove Setting
        </Less3Button>,
        <Less3Button key="cancel" onClick={onClose}>
          Cancel
        </Less3Button>,
        <Less3Button
          key="save"
          type="primary"
          onClick={handleSave}
          loading={isWriting}
          disabled={!selected || selected === current}
        >
          Save
        </Less3Button>,
      ]}
      width={640}
      centered
      keyboard={true}
    >
      {isLoading || isFetching ? (
        <div style={{ textAlign: 'center', padding: '24px' }}>Loading ownership controls...</div>
      ) : isError ? (
        <Less3Text type="danger">{errorText(error, 'Failed to load ownership controls')}</Less3Text>
      ) : (
        <Less3Flex vertical gap={12}>
          <Less3Text>
            Current: <strong data-testid="current-object-ownership">{describeObjectOwnership(current)}</strong>
          </Less3Text>
          <Less3Select
            aria-label="Object ownership"
            options={OBJECT_OWNERSHIP_OPTIONS}
            placeholder="Select object ownership"
            value={selected}
            onChange={(value) => setSelected(value as BucketObjectOwnership)}
            style={{ width: '100%' }}
          />
          <Less3Text type="secondary" fontSize={12}>
            BucketOwnerEnforced, which disables ACLs, is not available: Less3 authorizes requests with ACLs.
          </Less3Text>
        </Less3Flex>
      )}
    </Less3Modal>
  );
};

export default OwnershipControlsModal;
