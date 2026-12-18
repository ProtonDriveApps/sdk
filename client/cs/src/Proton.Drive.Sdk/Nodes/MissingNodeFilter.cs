using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Nodes;

internal static class MissingNodeFilter
{
    extension<T>(Result<T, Exception> result)
    {
        /// <summary>
        /// Gets the value of the result of a requested node, tells that the node does not exist by returning <c>false</c>,
        /// and throws the original exception of any other failure, including a missing ancestor.
        /// </summary>
        public bool GetValueUnlessMissing([NotNullWhen(true)] out T? value)
        {
            if (result.TryGetValueElseError(out value, out var error))
            {
                return true;
            }

            if (error is not NodeNotFoundException)
            {
                ExceptionDispatchInfo.Throw(error);
            }

            return false;
        }
    }
}
