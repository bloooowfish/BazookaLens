using System;
using System.Text.RegularExpressions;

namespace BazookaLens.Diagnostics;

internal static partial class DiagnosticReportRedactor
{
    public const string RedactedUserToken = "<USER>";

    public static string Redact(string text, string? userProfilePath = null, string? userName = null)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        var resolvedProfile = userProfilePath ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var resolvedUserName = userName ?? Environment.UserName;
        var result = text;

        if (!string.IsNullOrWhiteSpace(resolvedProfile))
        {
            var trimmedBackslash = resolvedProfile.Trim().TrimEnd('\\', '/');
            if (!string.IsNullOrEmpty(trimmedBackslash))
            {
                result = result.Replace(trimmedBackslash, RedactedUserToken, StringComparison.OrdinalIgnoreCase);

                var forwardVariant = trimmedBackslash.Replace('\\', '/');
                if (!string.Equals(forwardVariant, trimmedBackslash, StringComparison.Ordinal))
                    result = result.Replace(forwardVariant, RedactedUserToken, StringComparison.OrdinalIgnoreCase);

                var backslashVariant = trimmedBackslash.Replace('/', '\\');
                if (!string.Equals(backslashVariant, trimmedBackslash, StringComparison.Ordinal))
                    result = result.Replace(backslashVariant, RedactedUserToken, StringComparison.OrdinalIgnoreCase);
            }
        }

        if (!string.IsNullOrWhiteSpace(resolvedUserName))
        {
            var escapedUser = Regex.Escape(resolvedUserName.Trim());
            var explicitUserPathPattern = $"(?:[A-Za-z]:)?([\\\\/])Users\\1{escapedUser}(?=$|[\\\\/\\r\\n\"'<>|,;\\s])";
            result = Regex.Replace(
                result,
                explicitUserPathPattern,
                RedactedUserToken,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        result = GenericUsersPathRegex().Replace(result, RedactedUserToken);
        return result;
    }

    [GeneratedRegex(@"(?:[A-Za-z]:)?([\\/])Users\1[^\\/\r\n""'<>|,;\s]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GenericUsersPathRegex();
}
