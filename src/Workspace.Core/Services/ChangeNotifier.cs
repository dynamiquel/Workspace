using Microsoft.Extensions.Logging;

namespace Workspace.Core.Services;

public sealed partial class ChangeNotifier(ILogger<ChangeNotifier> logger) : IChangeNotifier
{
    public event EventHandler<ChangeScope>? Changed;

    public void Publish(ChangeScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (Changed is not { } handlers)
        {
            return;
        }

        // One failing subscriber must not stop the others from refreshing.
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<ChangeScope>>())
        {
            try
            {
                handler(this, scope);
            }
            catch (Exception ex)
            {
                LogHandlerFailed(logger, scope, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "A change handler failed for {Scope}")]
    private static partial void LogHandlerFailed(ILogger logger, ChangeScope scope, Exception exception);
}
