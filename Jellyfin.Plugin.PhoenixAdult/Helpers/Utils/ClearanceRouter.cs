using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace PhoenixAdult.Helpers.Utils
{
    /// <summary>
    /// Sends a request through the clearance branch unless the caller pinned its own User-Agent.
    /// </summary>
    /// <remarks>
    /// FlareSolverrSharp's ClearanceHandler replaces the User-Agent of every request with the
    /// solver's browser agent once a challenge has been solved, and a site that rejects browser
    /// agents (r18.dev) then never clears.
    /// </remarks>
    internal sealed class ClearanceRouter : HttpMessageHandler
    {
        /// <summary>
        /// Request option marking a request whose User-Agent must reach the site untouched.
        /// </summary>
        internal static readonly HttpRequestOptionsKey<bool> SkipClearance = new HttpRequestOptionsKey<bool>("SkipClearance");

        private readonly HttpMessageInvoker clearance;
        private readonly HttpMessageInvoker direct;

        internal ClearanceRouter(HttpMessageHandler clearanceHandler, HttpMessageHandler directHandler)
        {
            this.clearance = new HttpMessageInvoker(clearanceHandler, disposeHandler: true);
            this.direct = new HttpMessageInvoker(directHandler, disposeHandler: true);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => request.Options.TryGetValue(SkipClearance, out var skip) && skip
                ? this.direct.SendAsync(request, cancellationToken)
                : this.clearance.SendAsync(request, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this.clearance.Dispose();
                this.direct.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
