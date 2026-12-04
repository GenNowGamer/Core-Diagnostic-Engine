using System;
using System.Text.RegularExpressions;

namespace ToolkitGUI.Services.Assistant
{
    /// <summary>
    /// Deterministically scrubs personal client data (user profile paths, emails, IPv4s,
    /// current Windows username/machine name) before any prompt leaves the PC.
    /// </summary>
    public static class CloudAiPiiScrubber
    {
        private static readonly Regex UserProfilePathRegex = new(
            @"([A-Za-z]:\\Users\\)([^\\\r\n""'<>|/\s]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex EmailRegex = new(
            @"\b[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\b",
            RegexOptions.Compiled);

        private static readonly Regex Ipv4Regex = new(
            @"\b(?:(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\.){3}(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\b",
            RegexOptions.Compiled);

        public static string Scrub(string? input, string? userNameOverride = null, string? machineNameOverride = null)
        {
            if (string.IsNullOrEmpty(input))
                return string.Empty;

            var result = UserProfilePathRegex.Replace(input, match =>
            {
                var prefix = match.Groups[1].Value;
                var folder = match.Groups[2].Value;
                if (string.Equals(folder, "Public", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(folder, "Default", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(folder, "Default User", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(folder, "All Users", StringComparison.OrdinalIgnoreCase))
                {
                    return match.Value;
                }
                return $"{prefix}<USER>";
            });

            result = EmailRegex.Replace(result, "<EMAIL>");

            result = Ipv4Regex.Replace(result, match =>
            {
                var ip = match.Value;
                if (ip == "127.0.0.1" || ip == "0.0.0.0" || ip == "255.255.255.255")
                    return ip;
                return "<IP>";
            });

            var userName = userNameOverride ?? Environment.UserName;
            if (!string.IsNullOrWhiteSpace(userName) && userName.Length >= 3)
            {
                result = Regex.Replace(
                    result,
                    $@"\b{Regex.Escape(userName)}\b",
                    "<USER>",
                    RegexOptions.IgnoreCase);
            }

            var machineName = machineNameOverride ?? Environment.MachineName;
            if (!string.IsNullOrWhiteSpace(machineName) && machineName.Length >= 3)
            {
                result = Regex.Replace(
                    result,
                    $@"\b{Regex.Escape(machineName)}\b",
                    "<HOST>",
                    RegexOptions.IgnoreCase);
            }

            return result;
        }
    }
}
