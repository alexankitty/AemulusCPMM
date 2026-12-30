using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AemulusModManager.Utilities;

public record TomlEntry(string Key, string Table, TomlValue Value, int Start, int End, string Comment, List<string> Notes);

public class TomlFile {
    private static readonly UTF8Encoding Encoding = new(false, true);

    private record Section(string Name, int Start, int HeaderEnd);

    private readonly List<Section> _sections = new() { new Section("", 0, 0) };

    public string Text { get; }
    public List<TomlEntry> Entries { get; } = new();
    public Dictionary<string, string> TableComments { get; } = new();
    public Dictionary<string, List<string>> TableNotes { get; } = new();

    public TomlFile(string text) {
        Text = text;
        Parse();
    }

    public static TomlFile Read(string path) {
        try {
            return new TomlFile(Encoding.GetString(File.ReadAllBytes(path)));
        }
        catch (DecoderFallbackException) {
            throw new FormatException("it isn't UTF-8 text");
        }
    }

    public static void Write(string path, string text) => File.WriteAllBytes(path, Encoding.GetBytes(text));

    public static string NameOf(IEnumerable<string> parts) => string.Join('.', parts.Select(part => part.Length > 0 && part.All(TomlReader.IsBare) ? part : TomlValue.Quote(part)));

    public static List<string> PartsOf(string name) {
        var reader = new TomlReader(name);
        var parts = reader.ReadKey();
        if (!reader.IsAtEnd) throw reader.Error("the name isn't valid");
        return parts;
    }

    public TomlEntry? Find(string key) => Entries.FirstOrDefault(entry => entry.Key == key);

    public TomlFile With(IReadOnlyDictionary<string, TomlValue> values) {
        var text = new StringBuilder(Text);
        foreach (var entry in Entries.Where(entry => values.TryGetValue(entry.Key, out var value) && !value.Equals(entry.Value)).OrderByDescending(entry => entry.Start))
            text.Remove(entry.Start, entry.End - entry.Start).Insert(entry.Start, values[entry.Key].Raw);
        return values.Where(value => Find(value.Key) == null).Aggregate(new TomlFile(text.ToString()), (file, value) => file.WithNew(value.Key, value.Value));
    }

    private TomlFile WithNew(string key, TomlValue value) {
        var parts = PartsOf(key);
        var parent = NameOf(parts.SkipLast(1));
        var section = _sections.LastOrDefault(section => section.Name == parent) ?? (Entries.FirstOrDefault(entry => entry.Key.StartsWith($"{parent}.") && entry.Table != parent && !entry.Table.StartsWith($"{parent}.")) is { } dotted ? _sections.Last(section => section.Name == dotted.Table) : null);
        var newLine = Text.Contains("\r\n") ? "\r\n" : "\n";
        if (section == null)
            return new TomlFile($"{Text.TrimEnd()}{newLine}{newLine}[{parent}]{newLine}{NameOf(parts.TakeLast(1))} = {value.Raw}{newLine}");
        var line = $"{NameOf(parts.Skip(section.Name == "" ? 0 : PartsOf(section.Name).Count))} = {value.Raw}{newLine}";
        var next = _sections.SkipWhile(other => other != section).Skip(1).FirstOrDefault();
        var last = Entries.LastOrDefault(entry => entry.Start >= section.HeaderEnd && (next == null || entry.Start < next.Start));
        var position = last == null ? section.HeaderEnd : LineEnd(last.End);
        if (last == null && section.Name == "") {
            position = next == null ? Text.Length : next.Start;
            line += next == null ? "" : newLine;
        }
        if (position > 0 && Text[position - 1] != '\n' && Text[position - 1] != '\uFEFF') line = newLine + line;
        return new TomlFile(Text.Insert(position, line));
    }

    private int LineEnd(int position) {
        var end = Text.IndexOf('\n', position);
        return end < 0 ? Text.Length : end + 1;
    }

    private void Parse() {
        var reader = new TomlReader(Text);
        var comment = new List<string>();
        var notes = new List<string>();
        var tables = new HashSet<string>();
        var table = "";
        var commentStart = 0;
        reader.SkipMark();

        void EndComment() {
            if (comment.Any(line => line != "")) notes.Add(Join(comment));
            comment.Clear();
        }

        while (true) {
            reader.SkipSpaces();
            if (reader.IsAtEnd) break;
            if (reader.IsAtLineEnd) {
                EndComment();
                reader.ReadLineEnd();
                continue;
            }
            if (comment.Count == 0) commentStart = reader.Position;
            if (reader.Next == '#') {
                comment.Add(reader.ReadComment());
                reader.ReadLineEnd();
                continue;
            }
            if (reader.Next == '[') {
                table = NameOf(reader.ReadHeader());
                if (!tables.Add(table) || Entries.Any(entry => entry.Key.StartsWith($"{table}.") && !$"{entry.Table}.".StartsWith($"{table}."))) throw reader.Error($"[{table}] is there twice");
                if (Entries.Any(entry => $"{table}.".StartsWith($"{entry.Key}."))) throw reader.Error($"{table} is already a setting");
                TableComments[table] = Join(comment);
                TableNotes[table] = notes.ToList();
                reader.ReadRest();
                _sections.Add(new Section(table, commentStart, reader.Position));
            }
            else {
                var parts = reader.ReadKey();
                var key = table == "" ? NameOf(parts) : $"{table}.{NameOf(parts)}";
                reader.Expect('=');
                reader.SkipSpaces();
                var start = reader.Position;
                var value = reader.ReadValue();
                if (Entries.Any(entry => entry.Key == key || entry.Key.StartsWith($"{key}.") || key.StartsWith($"{entry.Key}.")) || tables.Any(other => other == key || other.StartsWith($"{key}.")) || Enumerable.Range(1, parts.Count - 1).Any(count => tables.Contains((table == "" ? "" : $"{table}.") + NameOf(parts.Take(count))))) throw reader.Error($"{key} is there twice");
                Entries.Add(new TomlEntry(key, table, value, start, reader.Position, Join(comment), notes.ToList()));
                reader.ReadRest();
            }
            comment.Clear();
            notes.Clear();
        }
    }

    private static string Join(List<string> lines) => string.Join('\n', lines).Trim();
}
