using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace AemulusModManager.Utilities;

public static class PackageVersion {
    public static string? Find(string? text) => Regex.Match(text ?? "", @"\d+(\.\d+)*") is { Success: true } match ? match.Value : null;

    public static bool IsNewer(string? version, string? other) {
        if (Find(version) is not { } found || Find(other) is not { } otherFound) return false;
        var numbers = found.Split('.');
        var otherNumbers = otherFound.Split('.');
        return Enumerable.Range(0, Math.Max(numbers.Length, otherNumbers.Length)).Select(index => Compare(NumberAt(numbers, index), NumberAt(otherNumbers, index))).FirstOrDefault(result => result != 0) > 0;
    }

    private static string NumberAt(string[] numbers, int index) => index < numbers.Length ? numbers[index].TrimStart('0') : "";

    private static int Compare(string number, string other) => number.Length != other.Length ? number.Length.CompareTo(other.Length) : string.CompareOrdinal(number, other);
}
