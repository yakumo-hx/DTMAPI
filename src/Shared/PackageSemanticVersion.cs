using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DTMAPI.Internal.Authoring
{
    // Numeric components are strings: SemVer imposes no Int32/Int64 size ceiling.
    internal sealed class PackageSemanticVersion : IComparable<PackageSemanticVersion>
    {
        private static readonly Regex Syntax = new Regex(
            @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?\z",
            RegexOptions.CultureInvariant);
        private readonly string[] core;
        private readonly string[] prerelease;
        private PackageSemanticVersion(string text, string[] core, string[] prerelease)
        { Text = text; this.core = core; this.prerelease = prerelease; }
        public string Text { get; }
        public bool IsPrerelease => prerelease.Length != 0;

        public static PackageSemanticVersion Parse(string text) =>
            ReadSemanticVersion(text, out var error) ?? throw new InvalidDataException(error);

        internal static PackageSemanticVersion? ReadSemanticVersion(string text, out string error)
        {
            error = "dependency-version-invalid: expected complete SemVer 2.";
            if (text == null || text.Length > 4096) return null;
            Match match = Syntax.Match(text);
            if (!match.Success)
            {
                error = "dependency-version-invalid: " + text;
                return null;
            }
            string[] pre = match.Groups[4].Success ? match.Groups[4].Value.Split('.') : Array.Empty<string>();
            if (pre.Any(part => Numeric(part) && part.Length > 1 && part[0] == '0'))
            {
                error = "dependency-version-invalid: numeric prerelease has a leading zero: " + text;
                return null;
            }
            return new PackageSemanticVersion(text, new[] { match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value, "0" }, pre);
        }

        // Runtime versions historically accept two to four numeric components and ignore suffixes.
        internal static int? CompareRuntimeToMinimum(string actual, string minimum)
        {
            if (string.IsNullOrWhiteSpace(minimum)) return 0;
            var installed = ReadRuntimeVersion(actual);
            var requested = ReadRuntimeVersion(minimum);
            return installed == null || requested == null ? (int?)null : installed.CompareTo(requested);
        }

        private static PackageSemanticVersion? ReadRuntimeVersion(string text)
        {
            string numeric = text.Trim();
            int suffix = numeric.IndexOfAny(new[] { '-', '+' });
            if (suffix >= 0) numeric = numeric.Substring(0, suffix);
            if (!Version.TryParse(numeric, out var version)) return null;
            string Component(int n) => Math.Max(n, 0).ToString(CultureInfo.InvariantCulture);
            var parts = new[] { Component(version.Major), Component(version.Minor), Component(version.Build), Component(version.Revision) };
            return new PackageSemanticVersion(text, parts, Array.Empty<string>());
        }

        public int CompareTo(PackageSemanticVersion? other)
        {
            if (other == null) return 1;
            for (int i = 0; i < core.Length; i++)
            { int result = CompareNumeric(core[i], other.core[i]); if (result != 0) return result; }
            if (!IsPrerelease || !other.IsPrerelease) return IsPrerelease == other.IsPrerelease ? 0 : IsPrerelease ? -1 : 1;
            for (int i = 0; i < Math.Min(prerelease.Length, other.prerelease.Length); i++)
            {
                string left = prerelease[i], right = other.prerelease[i];
                bool ln = Numeric(left), rn = Numeric(right);
                int result = ln && rn ? CompareNumeric(left, right) : ln != rn ? ln ? -1 : 1 : string.CompareOrdinal(left, right);
                if (result != 0) return result;
            }
            return prerelease.Length.CompareTo(other.prerelease.Length);
        }

        private static bool Numeric(string value) => value.All(c => c >= '0' && c <= '9');
        private static int CompareNumeric(string left, string right) => left.Length == right.Length
            ? string.CompareOrdinal(left, right) : left.Length.CompareTo(right.Length);
    }

    internal sealed class PackageVersionRange
    {
        public PackageVersionRange(string minimumInclusive, string? maximumExclusive, bool includePrerelease)
        {
            Minimum = PackageSemanticVersion.Parse(minimumInclusive);
            Maximum = maximumExclusive == null ? null : PackageSemanticVersion.Parse(maximumExclusive);
            if (Maximum != null && Minimum.CompareTo(Maximum) >= 0)
                throw new InvalidDataException("dependency-range-invalid: maximumExclusive must exceed minimumInclusive.");
            IncludePrerelease = includePrerelease;
        }
        public PackageSemanticVersion Minimum { get; }
        public PackageSemanticVersion? Maximum { get; }
        public bool IncludePrerelease { get; }
        public bool Contains(PackageSemanticVersion version) => (!version.IsPrerelease || IncludePrerelease)
            && version.CompareTo(Minimum) >= 0 && (Maximum == null || version.CompareTo(Maximum) < 0);
    }
}
