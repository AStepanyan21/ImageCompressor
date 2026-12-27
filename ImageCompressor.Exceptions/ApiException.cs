namespace ImageCompressor.Exceptions;

public class ApiException : Exception
{
    public override string Message { get; } = "Bad request";
    public int StatusCode { init; get; } = 400;

    public ApiException()
    {
    }

    public ApiException(string message, int statusCode)
    {
        Message = message;
        StatusCode = statusCode;
    }

    public ApiException(string message)
    {
        Message = message;
    }
}