namespace backend.Model.Enums;

public enum UploadStatus
{
    Queued = 0,
    Encrypting = 1,
    Encrypted = 2,
    Uploading = 3,
    Completed = 4,
    Failed = 5,
}

public static class UploadStatusExtensions
{
    public static bool IsTerminal(this UploadStatus status) =>
        status is UploadStatus.Completed or UploadStatus.Failed;
}
