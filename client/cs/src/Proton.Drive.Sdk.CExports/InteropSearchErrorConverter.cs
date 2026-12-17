using Proton.Drive.Sdk.Search;

namespace Proton.Drive.Sdk.CExports;

internal static class InteropSearchErrorConverter
{
    public static bool TrySetDomainAndCodes(Error error, Exception exception)
    {
        if (exception is not SearchException searchException)
        {
            return false;
        }

        error.Domain = ErrorDomain.BusinessLogic;

        error.Message = searchException.FlattenMessage();

        return true;
    }
}
