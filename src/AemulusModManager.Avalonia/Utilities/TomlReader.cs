using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AemulusModManager.Utilities;

public enum TomlKind { Text, Whole, Number, Switch, Other }

public record TomlValue(TomlKind Kind, object Value, string Raw) {
    public virtual bool Equals(TomlValue? other) => other != null && Kind == other.Kind && Value.Equals(other.Value);

    public override int GetHashCode() => Value.GetHashCode();

    public static TomlValue Of(string text) => new(TomlKind.Text, text, Quote(text));

    public static TomlValue Of(bool value) => new(TomlKind.Switch, value, value ? "true" : "false");

    public static TomlValue Of(decimal number, TomlKind kind) {
        var text = number.ToString(CultureInfo.InvariantCulture);
        return Parse(kind == TomlKind.Number && !text.Contains('.') ? $"{text}.0" : text);
    }

    public static TomlValue Parse(string raw) {
        var reader = new TomlReader(raw.Trim());
        var value = reader.ReadValue();
        if (!reader.IsAtEnd) throw reader.Error("there is something after the value");
        return value;
    }

    public static TomlValue? TryParse(string raw) {
        try {
            return Parse(raw);
        }
        catch (FormatException) {
            return null;
        }
    }

    public static string Quote(string text) {
        var quoted = new StringBuilder("\"");
        foreach (var letter in text)
            quoted.Append(letter switch { '"' => "\\\"", '\\' => "\\\\", '\n' => "\\n", '\r' => "\\r", '\t' => "\\t", < ' ' or '\x7f' => $"\\u{(int)letter:x4}", _ => letter.ToString() });
        return quoted.Append('"').ToString();
    }
}

public class TomlReader {
    private const string Digits = @"[0-9](_?[0-9])*";
    private static readonly Regex Whole = new($@"^[+-]?(0|[1-9](_?[0-9])*)$");
    private static readonly Regex Based = new(@"^0(x[0-9A-Fa-f](_?[0-9A-Fa-f])*|o[0-7](_?[0-7])*|b[01](_?[01])*)$");
    private static readonly Regex Number = new($@"^[+-]?(0|[1-9](_?[0-9])*)(\.{Digits})?([eE][+-]?{Digits})?$");
    private static readonly Regex OtherWord = new(@"^([+-]?(inf|nan)|\d{4}-\d\d-\d\d([Tt ]\d\d:\d\d(:\d\d(\.\d+)?)?([Zz]|[+-]\d\d:\d\d)?)?|\d\d:\d\d(:\d\d(\.\d+)?)?)$");

    private readonly string _text;

    public TomlReader(string text) => _text = text;

    public int Position { get; private set; }
    public bool IsAtEnd => Position >= _text.Length;
    public char Next => IsAtEnd ? '\0' : _text[Position];
    public bool IsAtLineEnd => Next == '\n' || StartsWith("\r\n");

    public static bool IsBare(char letter) => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-';

    public FormatException Error(string message) => new($"line {_text.AsSpan(0, Math.Min(Position, _text.Length)).Count('\n') + 1}: {message}");

    public void SkipMark() {
        if (Next == '\uFEFF') Position++;
    }

    public void SkipSpaces() {
        while (Next is ' ' or '\t') Position++;
    }

    public void Expect(char letter) {
        SkipSpaces();
        if (IsAtEnd || Next != letter) throw Error($"{letter} is missing");
        Position++;
    }

    public string ReadComment() {
        var start = ++Position;
        while (!IsAtEnd && !IsAtLineEnd) CheckLetter(_text[Position++]);
        var comment = _text[start..Position];
        return comment.StartsWith(' ') ? comment[1..].TrimEnd() : comment.TrimEnd();
    }

    public void ReadLineEnd() {
        if (IsAtEnd) return;
        if (!IsAtLineEnd) throw Error("there is something after the value");
        Position += Next == '\r' ? 2 : 1;
    }

    public void ReadRest() {
        SkipSpaces();
        if (Next == '#') ReadComment();
        ReadLineEnd();
    }

    public List<string> ReadHeader() {
        Position++;
        if (Next == '[') throw Error("[[lists of tables]] aren't supported");
        var parts = ReadKey();
        Expect(']');
        return parts;
    }

    public List<string> ReadKey() {
        var parts = new List<string>();
        while (true) {
            SkipSpaces();
            if (Next is '"' or '\'')
                parts.Add(ReadText(false));
            else {
                var start = Position;
                while (IsBare(Next)) Position++;
                if (Position == start) throw Error("the name of the setting isn't valid");
                parts.Add(_text[start..Position]);
            }
            SkipSpaces();
            if (Next != '.') return parts;
            Position++;
        }
    }

    public TomlValue ReadValue() {
        var start = Position;
        if (Next is '"' or '\'') return new TomlValue(TomlKind.Text, ReadText(true), _text[start..Position]);
        if (Next is '[' or '{') {
            if (Next == '[') ReadList();
            else ReadInlineTable();
            return new TomlValue(TomlKind.Other, _text[start..Position], _text[start..Position]);
        }
        while (char.IsAsciiLetterOrDigit(Next) || Next is '_' or '-' or '+' or '.' or ':') Position++;
        if (Next == ' ' && Regex.IsMatch(_text[start..Position], @"^\d{4}-\d\d-\d\d$") && Regex.IsMatch(_text[Position..Math.Min(_text.Length, Position + 4)], @"^ \d\d:"))
            for (Position++; char.IsAsciiLetterOrDigit(Next) || Next is '-' or '+' or '.' or ':';) Position++;
        var word = _text[start..Position];
        var plain = word.Replace("_", "");
        if (word is "true" or "false") return new TomlValue(TomlKind.Switch, word == "true", word);
        if (Based.IsMatch(word) && TryConvert(plain) is { } based) return new TomlValue(TomlKind.Whole, based, word);
        if (Whole.IsMatch(word) && long.TryParse(plain, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole)) return new TomlValue(TomlKind.Whole, whole, word);
        if (Number.IsMatch(word) && !Whole.IsMatch(word)) return new TomlValue(TomlKind.Number, double.Parse(plain, NumberStyles.Float, CultureInfo.InvariantCulture), word);
        if (OtherWord.IsMatch(word)) return new TomlValue(TomlKind.Other, word, word);
        throw Error(word == "" ? "the value is missing" : $"{word} isn't a valid value. Text needs quotes");
    }

    private static long? TryConvert(string text) {
        try {
            return Convert.ToInt64(text[2..], text[1] switch { 'x' => 16, 'o' => 8, _ => 2 });
        }
        catch (OverflowException) {
            return null;
        }
    }

    private bool StartsWith(string text) => string.CompareOrdinal(_text, Position, text, 0, text.Length) == 0;

    private void SkipLines() {
        while (true) {
            SkipSpaces();
            if (Next == '#') ReadComment();
            if (!IsAtLineEnd) return;
            ReadLineEnd();
        }
    }

    private void ReadList() {
        Position++;
        for (SkipLines(); Next != ']'; SkipLines()) {
            ReadValue();
            SkipLines();
            if (Next == ',') Position++;
            else if (Next != ']') throw Error("the list isn't closed");
        }
        Position++;
    }

    private void ReadInlineTable() {
        Position++;
        SkipSpaces();
        while (Next != '}') {
            ReadKey();
            Expect('=');
            SkipSpaces();
            ReadValue();
            SkipSpaces();
            if (Next == ',') {
                Position++;
                SkipSpaces();
                if (Next == '}') throw Error("there is a comma too many");
            }
            else if (Next != '}') throw Error("the { isn't closed");
        }
        Position++;
    }

    private string ReadText(bool allowLines) {
        var quote = Next;
        var isLong = allowLines && StartsWith(new string(quote, 3));
        var end = new string(quote, isLong ? 3 : 1);
        var text = new StringBuilder();
        Position += end.Length;
        if (isLong && IsAtLineEnd) ReadLineEnd();
        while (!StartsWith(end)) {
            if (IsAtEnd || !isLong && IsAtLineEnd) throw Error("the text isn't closed");
            if (quote == '"' && Next == '\\') ReadEscape(text, isLong);
            else if (IsAtLineEnd) {
                ReadLineEnd();
                text.Append('\n');
            }
            else {
                CheckLetter(Next);
                text.Append(_text[Position++]);
            }
        }
        Position += end.Length;
        for (var extra = 0; isLong && extra < 2 && Next == quote; extra++, Position++) text.Append(quote);
        return text.ToString();
    }

    private void ReadEscape(StringBuilder text, bool isLong) {
        Position++;
        var letter = Next;
        if (isLong && (letter is ' ' or '\t' || IsAtLineEnd)) {
            SkipSpaces();
            if (!IsAtLineEnd) throw Error("\\ is followed by a space");
            while (Next is ' ' or '\t' || IsAtLineEnd) {
                SkipSpaces();
                if (IsAtLineEnd) ReadLineEnd();
            }
            return;
        }
        Position++;
        var length = letter switch { 'u' => 4, 'U' => 8, _ => 0 };
        if (length > 0) {
            if (Position + length > _text.Length || !_text.AsSpan(Position, length).ToString().All(char.IsAsciiHexDigit)) throw Error($"\\{letter} needs {length} hexadecimal digits");
            var code = Convert.ToUInt32(_text.Substring(Position, length), 16);
            if (!Rune.IsValid(code)) throw Error($"\\{letter} isn't a letter");
            Position += length;
            text.Append(new Rune(code).ToString());
            return;
        }
        text.Append(letter switch { 'b' => '\b', 't' => '\t', 'n' => '\n', 'f' => '\f', 'r' => '\r', '"' => '"', '\\' => '\\', _ => throw Error($"\\{letter} isn't known in text") });
    }

    private void CheckLetter(char letter) {
        if (letter < ' ' && letter != '\t' || letter == '\x7f') throw Error("there is a control character");
    }
}
