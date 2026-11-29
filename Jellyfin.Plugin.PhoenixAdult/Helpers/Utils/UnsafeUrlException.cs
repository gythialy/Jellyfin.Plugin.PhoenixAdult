using System;
using System.Net.Http;

namespace PhoenixAdult.Helpers.Utils
{
    internal sealed class UnsafeUrlException : HttpRequestException
    {
        public UnsafeUrlException(string message)
            : base(message)
        {
        }

        public UnsafeUrlException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
