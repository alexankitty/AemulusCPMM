using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AemulusModManager.Utilities;

public class IniFile {
    private readonly string _path;
    private readonly List<string> _lines;

    public IniFile(string path) {
        _path = path;
        _lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
    }

    public List<string> GetAll(string section, string key) => FindEntries(section, key).Select(index => ValueOf(_lines[index])).ToList();

    public void Add(string section, string key, string value) {
        var (start, end) = FindSection(section);
        if (start < 0) {
            if (_lines.Count > 0 && _lines[^1].Trim() != "") _lines.Add("");
            _lines.Add($"[{section}]");
            end = _lines.Count;
        }
        else {
            while (end > start + 1 && _lines[end - 1].Trim() == "") end--;
        }
        _lines.Insert(end, $"{key} = {value}");
    }

    public void Remove(string section, string key, string? value = null) {
        foreach (var index in FindEntries(section, key).Where(index => value == null || ValueOf(_lines[index]) == value).Reverse().ToList())
            _lines.RemoveAt(index);
        var (start, end) = FindSection(section);
        if (start >= 0 && _lines.GetRange(start + 1, end - start - 1).All(line => line.Trim() == ""))
            _lines.RemoveRange(start, end - start);
    }

    public void Save() {
        if (_lines.All(line => line.Trim() == "")) {
            if (File.Exists(_path)) File.Delete(_path);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllLines(_path, _lines);
    }

    private static string ValueOf(string line) => line[(line.IndexOf('=') + 1)..].Trim();

    private (int Start, int End) FindSection(string section) {
        var start = _lines.FindIndex(line => line.Trim().Equals($"[{section}]", StringComparison.OrdinalIgnoreCase));
        if (start < 0) return (-1, -1);
        var end = _lines.FindIndex(start + 1, line => line.TrimStart().StartsWith('['));
        return (start, end < 0 ? _lines.Count : end);
    }

    private List<int> FindEntries(string section, string key) {
        var (start, end) = FindSection(section);
        if (start < 0) return new List<int>();
        return Enumerable.Range(start + 1, end - start - 1).Where(index => _lines[index].Contains('=') && _lines[index][.._lines[index].IndexOf('=')].Trim() == key).ToList();
    }
}
