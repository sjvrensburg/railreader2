using RailReader.Core;

namespace RailReader2.Services;

/// <summary>Runs an async UI handler's body. An exception that escapes an <c>async void</c> handler ends the
/// app (a clipboard or file-picker failure is enough); here it is logged instead.</summary>
internal static class UiTask
{
    public static async void Run(string context, Func<Task> body, Action<Exception>? onError = null)
    {
        try
        {
            await body();
        }
        catch (Exception ex)
        {
            RailReaderLogging.Logger.Error($"[{context}] failed", ex);
            onError?.Invoke(ex);
        }
    }
}
