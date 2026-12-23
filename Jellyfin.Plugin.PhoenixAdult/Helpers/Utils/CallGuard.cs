using System;
using System.Threading;
using System.Threading.Tasks;

namespace PhoenixAdult.Helpers.Utils
{
    /// <summary>
    /// One error policy for site calls: cancellation propagates, everything else is logged
    /// (type and message, with the site tag) and turned into a fallback value.
    /// Sites keep only the catches that handle a specific exception.
    /// </summary>
    internal static class CallGuard
    {
        /// <summary>Run an async site call under the shared policy.</summary>
        /// <typeparam name="T">Result type.</typeparam>
        /// <param name="tag">Site tag for the log line, e.g. "[SOD]".</param>
        /// <param name="action">The call.</param>
        /// <param name="fallback">Value returned on failure.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The call's result, or <paramref name="fallback"/>.</returns>
        public static async Task<T> RunAsync<T>(string tag, Func<Task<T>> action, T fallback, CancellationToken cancellationToken)
        {
            try
            {
                return await action().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                Log(tag, e);
                return fallback;
            }
        }

        /// <summary>Run an async site call that has no result, under the shared policy.</summary>
        /// <param name="tag">Site tag for the log line.</param>
        /// <param name="action">The call.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the call finished or failed.</returns>
        public static async Task RunAsync(string tag, Func<Task> action, CancellationToken cancellationToken)
        {
            try
            {
                await action().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                Log(tag, e);
            }
        }

        /// <summary>Run a synchronous site call under the shared policy.</summary>
        /// <typeparam name="T">Result type.</typeparam>
        /// <param name="tag">Site tag for the log line.</param>
        /// <param name="action">The call.</param>
        /// <param name="fallback">Value returned on failure.</param>
        /// <returns>The call's result, or <paramref name="fallback"/>.</returns>
        public static T Run<T>(string tag, Func<T> action, T fallback)
        {
            try
            {
                return action();
            }
            catch (Exception e)
            {
                Log(tag, e);
                return fallback;
            }
        }

        private static void Log(string tag, Exception e)
            => Logger.Error($"{tag} {e.GetType().Name}: {e.Message}");
    }
}
