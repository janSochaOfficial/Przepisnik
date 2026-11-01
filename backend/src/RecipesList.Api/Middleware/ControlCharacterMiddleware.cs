using RecipesList.Core.Common;
using RecipesList.Core.Transfer;

namespace RecipesList.Api.Middleware;

/// <summary>
/// Refuses control characters (U+0000–U+001F, U+007F) in one place (PROJECT D-51, audit B4): in the path and the query
/// string, and in every property name and string of a JSON request body. Tab, LF and CR stay allowed in JSON strings.
/// PostgreSQL cannot store U+0000, so without this a NUL anywhere in a text input is a 500. The answer is the same as
/// for malformed JSON: 400 <c>request.invalid</c> (through <see cref="BadHttpRequestException"/> and the exception handler).
/// </summary>
internal sealed class ControlCharacterMiddleware(RequestDelegate next)
{
    // The largest body that is scanned: the import file limit. A body that is known to be larger is left to its endpoint.
    private const long MaxScannedBytes = ExportFormat.MaxFileBytes;

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (ContainsControl(request))
        {
            throw new BadHttpRequestException("Control characters are not allowed.", StatusCodes.Status400BadRequest);
        }

        if (IsJson(request) && request.ContentLength is null or (> 0 and <= MaxScannedBytes))
        {
            var body = await ReadBodyAsync(request, context.RequestAborted);
            if (ControlCharacters.ContainsInJson(body.AsSpan()))
            {
                throw new BadHttpRequestException("Control characters are not allowed.", StatusCodes.Status400BadRequest);
            }

            request.Body = new MemoryStream(body, writable: false);
        }

        await next(context);
    }

    private static bool ContainsControl(HttpRequest request)
    {
        if (ControlCharacters.Contains(request.Path.Value))
        {
            return true;
        }

        foreach (var (key, values) in request.Query)
        {
            if (ControlCharacters.Contains(key))
            {
                return true;
            }

            foreach (var value in values)
            {
                if (ControlCharacters.Contains(value))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsJson(HttpRequest request) => request.HasJsonContentType();

    // Reads the whole body; one that turns out larger than the limit (chunked, no length) is refused as too large.
    private static async Task<byte[]> ReadBodyAsync(HttpRequest request, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxScannedBytes)
            {
                throw new BadHttpRequestException("The request body is too large.", StatusCodes.Status413PayloadTooLarge);
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
