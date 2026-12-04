using Microsoft.UI.Dispatching;
using PCHealth.Core.Interfaces;

namespace PCHealth.App.Services;

public sealed class WinUiDispatcherService : IDispatcherService
{
    private DispatcherQueue? _dispatcherQueue;

    public void Attach(DispatcherQueue dispatcherQueue)
    {
        _dispatcherQueue = dispatcherQueue ?? throw new ArgumentNullException(nameof(dispatcherQueue));
    }

    public Task RunOnUiThreadAsync(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (_dispatcherQueue is null || _dispatcherQueue.HasThreadAccess)
        {
            action();
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    action();
                    tcs.SetResult();
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            }))
        {
            tcs.SetException(new InvalidOperationException("No se pudo encolar la acción en el hilo de interfaz."));
        }

        return tcs.Task;
    }
}
