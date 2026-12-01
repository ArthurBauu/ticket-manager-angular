namespace TicketManager.Application.Common;

public sealed class AppException : Exception
{
    public AppException(int statusCode, string message, IReadOnlyDictionary<string, string>? errors = null)
        : base(message)
    {
        StatusCode = statusCode;
        Errors = errors;
    }

    public int StatusCode { get; }

    public IReadOnlyDictionary<string, string>? Errors { get; }
}