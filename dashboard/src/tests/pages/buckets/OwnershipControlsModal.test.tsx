import { screen, waitFor, fireEvent } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import OwnershipControlsModal, { describeObjectOwnership } from "#/page/buckets/OwnershipControlsModal";
import { renderWithRedux } from "../../store/utils";
import { message } from "#/utils/message";

const mockWriteOwnership = jest.fn();
const mockDeleteOwnership = jest.fn();
let mockOwnership: string | null = null;

jest.mock("#/store/slice/bucketsSlice", () => ({
  useGetBucketOwnershipControlsQuery: () => ({
    data: { objectOwnership: mockOwnership },
    isLoading: false,
    isFetching: false,
    isError: false,
    error: null,
  }),
  useWriteBucketOwnershipControlsMutation: () => [mockWriteOwnership, { isLoading: false }],
  useDeleteBucketOwnershipControlsMutation: () => [mockDeleteOwnership, { isLoading: false }],
}));

describe("OwnershipControlsModal", () => {
  const onClose = jest.fn();

  beforeEach(() => {
    jest.clearAllMocks();
    mockOwnership = null;
    mockWriteOwnership.mockReturnValue({ unwrap: jest.fn().mockResolvedValue({ success: true }) });
    mockDeleteOwnership.mockReturnValue({ unwrap: jest.fn().mockResolvedValue({ success: true }) });
  });

  it("describes an unset ownership as the object writer owning objects", () => {
    expect(describeObjectOwnership(null)).toBe("Not set (object writer owns objects)");
    expect(describeObjectOwnership("BucketOwnerPreferred")).toBe("BucketOwnerPreferred");
  });

  it("shows that no ownership controls are set and disables Remove", () => {
    renderWithRedux(<OwnershipControlsModal bucketName="b1" open={true} onClose={onClose} />);
    expect(screen.getByTestId("current-object-ownership")).toHaveTextContent("Not set (object writer owns objects)");
    expect(screen.getByRole("button", { name: /Remove Setting/ })).toBeDisabled();
    expect(screen.getByRole("button", { name: /Save/ })).toBeDisabled();
  });

  it("saves the selected ownership", async () => {
    jest.spyOn(message, "success").mockImplementation(() => undefined as any);
    renderWithRedux(<OwnershipControlsModal bucketName="b1" open={true} onClose={onClose} />);
    fireEvent.mouseDown(screen.getByRole("combobox"));
    await userEvent.click(await screen.findByText(/BucketOwnerPreferred \(the bucket owner/));
    await userEvent.click(screen.getByRole("button", { name: /Save/ }));
    await waitFor(() => {
      expect(mockWriteOwnership).toHaveBeenCalledWith({ bucketName: "b1", objectOwnership: "BucketOwnerPreferred" });
      expect(onClose).toHaveBeenCalled();
    });
  });

  it("removes an existing setting", async () => {
    mockOwnership = "ObjectWriter";
    jest.spyOn(message, "success").mockImplementation(() => undefined as any);
    renderWithRedux(<OwnershipControlsModal bucketName="b1" open={true} onClose={onClose} />);
    expect(screen.getByTestId("current-object-ownership")).toHaveTextContent("ObjectWriter");
    await userEvent.click(screen.getByRole("button", { name: /Remove Setting/ }));
    await waitFor(() => {
      expect(mockDeleteOwnership).toHaveBeenCalledWith({ bucketName: "b1" });
      expect(onClose).toHaveBeenCalled();
    });
  });

  it("reports a failed save", async () => {
    const errorSpy = jest.spyOn(message, "error").mockImplementation(() => undefined as any);
    mockOwnership = "ObjectWriter";
    mockWriteOwnership.mockReturnValue({
      unwrap: jest.fn().mockRejectedValue({ data: { data: "Failed to write bucket ownership controls: NotImplemented" } }),
    });
    renderWithRedux(<OwnershipControlsModal bucketName="b1" open={true} onClose={onClose} />);
    fireEvent.mouseDown(screen.getByRole("combobox"));
    await userEvent.click(await screen.findByText(/BucketOwnerPreferred \(the bucket owner/));
    await userEvent.click(screen.getByRole("button", { name: /Save/ }));
    await waitFor(() => {
      expect(errorSpy).toHaveBeenCalledWith("Failed to write bucket ownership controls: NotImplemented");
    });
    expect(onClose).not.toHaveBeenCalled();
  });
});
