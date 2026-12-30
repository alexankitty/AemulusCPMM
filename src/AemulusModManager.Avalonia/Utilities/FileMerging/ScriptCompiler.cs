using System;
using AemulusModManager.Avalonia.Utilities;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AemulusModManager.Utilities;

namespace AemulusModManager.Avalonia.Utilities.FileMerging;

/// <summary>
/// Cross-platform wrapper for AtlusScriptCompiler and AtlusPM1MessageScriptEditor.
/// </summary>
public static class ScriptCompiler {
    private static readonly string LogsDir = AppPaths.LogsDir;

    private static readonly Dictionary<string, (string Library, string Encoding, string FlowFormat, string MsgFormat)> GameInfo = new() {
        ["Persona 4 Golden"] = ("p4g", "P4", "V1", "V1"),
        ["Persona 4 Golden (Vita)"] = ("p4g", "P4", "V1", "V1"),
        ["Persona 3 FES"] = ("p3f", "P3", "V1", "V1"),
        ["Persona 5"] = ("p5", "P5", "V3BE", "V1BE"),
        ["Persona 3 Portable"] = ("p3p", "P3", "V1", "V1"),
        ["Persona 5 Royal (PS4)"] = ("p5r", "P5", "V3BE", "V1BE"),
        ["Persona 5 Royal (Switch)"] = ("p5r", "P5", "V3BE", "V1BE"),
        ["Persona Q2"] = ("pq2", "SJ", "V2", "V1"),
    };

    private static int RunCompiler(string args) {
        Directory.CreateDirectory(LogsDir);
        return ExternalTools.Run(ExternalTools.AtlusScriptCompiler, args, workingDir: LogsDir);
    }

    public static int RunPm1Editor(string path, string game) {
        if (!GameInfo.TryGetValue(game, out var info)) {
            ParallelLogger.Log($"[ERROR] No compiler info for game {game}");
            return -1;
        }
        return ExternalTools.Run(ExternalTools.PM1MessageScriptEditor, new[] { path, info.Encoding });
    }

    /// <summary>
    /// Compile a .flow or .msg file to .bf or .bmd using AtlusScriptCompiler CLI.
    /// </summary>
    public static bool Compile(string inFilePath, string outFile, string game, string? language, string modName = "") {
        if (!File.Exists(inFilePath))
            return false;
        if (!GameInfo.TryGetValue(game, out var info)) {
            ParallelLogger.Log($"[ERROR] No compiler info for game {game}");
            return false;
        }

        DateTime lastModified;
        try { lastModified = File.GetLastWriteTime(outFile); }
        catch (Exception e) {
            ParallelLogger.Log($"[ERROR] Error getting last write time for {outFile}: {e.Message}");
            return false;
        }

        var name = $"{modName}{(modName == "" ? "" : " - ")}{Path.GetFileName(inFilePath)}";
        var exitCode = 0;
        ParallelLogger.Log($"[INFO] Compiling {name}");
        string extension = Path.GetExtension(outFile).ToLowerInvariant();

        if (extension == ".pm1") {
            var compiledFile = Path.ChangeExtension(inFilePath, "pm1");
            if (compiledFile != outFile)
                File.Copy(outFile, compiledFile, true);
            exitCode = RunPm1Editor(inFilePath, game);
            if (compiledFile != outFile)
                File.Move(compiledFile, outFile, true);
        }
        else if (extension == ".bf") {
            var encoding = info.Encoding;
            var outFormat = info.FlowFormat;

            // Persona 5 bmds have a different outformat than their bfs
            if ((game == "Persona 5" || game == "Persona 5 Royal (PS4)" || game == "Persona 5 Royal (Switch)")
                && Path.GetExtension(inFilePath).ToLowerInvariant() == ".msg")
                outFormat = "V1BE";
            if (game == "Persona Q2" && Path.GetExtension(inFilePath).ToLowerInvariant() == ".msg")
                outFormat = "V1";

            // Use EFIGS encoding for non-English P5R
            if ((game == "Persona 5 Royal (PS4)" || game == "Persona 5 Royal (Switch)")
                && language != null && language != "English")
                encoding = "P5R_EFIGS";

            var args = $"\"{inFilePath}\" -Compile -OutFormat {outFormat} -Library {info.Library} -Encoding {encoding} -Out \"{outFile}\" -Hook";
            exitCode = RunCompiler(args);
        }
        else if (extension == ".bmd") {
            var encoding = info.Encoding;
            if ((game == "Persona 5 Royal (PS4)" || game == "Persona 5 Royal (Switch)")
                && language != null && language != "English")
                encoding = "P5R_EFIGS";

            var args = $"\"{inFilePath}\" -Compile -OutFormat {info.MsgFormat} -Library {info.Library} -Encoding {encoding} -Out \"{outFile}\"";
            exitCode = RunCompiler(args);
        }
        else {
            ParallelLogger.Log($"[ERROR] {extension} is not a supported file type");
            return false;
        }

        // Check if the file was written to (successfully compiled)
        if (exitCode == 0 && File.Exists(outFile) && File.GetLastWriteTime(outFile) > lastModified) {
            ParallelLogger.Log($"[INFO] Finished compiling {name}");
            return true;
        }
        else {
            var logFile = Path.Combine(LogsDir, "AtlusScriptCompiler.log");
            var newLog = Path.Combine(LogsDir, $"{name}.log");
            if (File.Exists(logFile)) {
                if (File.Exists(newLog)) File.Delete(newLog);
                File.Move(logFile, newLog);
            }
            ParallelLogger.Log($"[ERROR] Error compiling {name}. Check {newLog} for details.");
            return false;
        }
    }

    /// <summary>
    /// Decompile a .bf to .flow or .bmd to .msg using AtlusScriptCompiler CLI.
    /// </summary>
    public static bool Decompile(string inFilePath, string game, string? language) {
        if (!File.Exists(inFilePath))
            return false;
        if (!GameInfo.TryGetValue(game, out var info)) {
            ParallelLogger.Log($"[ERROR] No compiler info for game {game}");
            return false;
        }

        var encoding = info.Encoding;
        if ((game == "Persona 5 Royal (PS4)" || game == "Persona 5 Royal (Switch)")
            && language != null && language != "English")
            encoding = "P5R_EFIGS";

        var ext = Path.GetExtension(inFilePath).ToLowerInvariant();
        string outFormat;
        if (ext == ".bf")
            outFormat = info.FlowFormat;
        else if (ext == ".bmd")
            outFormat = info.MsgFormat;
        else {
            ParallelLogger.Log($"[ERROR] Cannot decompile {ext} files");
            return false;
        }

        var expectedOut = Path.ChangeExtension(inFilePath, ext == ".bmd" ? ".msg" : ".flow");
        var args = $"\"{inFilePath}\" -Decompile -Library {info.Library} -Encoding {encoding} -Out \"{expectedOut}\"";
        RunCompiler(args);

        return File.Exists(expectedOut);
    }

    /// <summary>
    /// Gets the path for a file relative to the game's file system.
    /// Cross-platform version using Path.DirectorySeparatorChar.
    /// </summary>
    public static string GetRelativePath(string file, string dir, string game, bool removeData = true) {
        var relativePath = Path.GetRelativePath(dir, file);
        if (game == "Persona 4 Golden" && removeData)
            relativePath = Path.Combine(relativePath.Split(Path.DirectorySeparatorChar).Skip(1).ToArray());
        return relativePath;
    }

    /// <summary>
    /// Parse messages from a .msg file (decompiled text format).
    /// </summary>
    public static Dictionary<string, string>? GetMessages(string file, string fileType) {
        try {
            string messagePattern = @"(\[.+ .+\])\s+((?:\[.*\s+?)+)";
            string text = File.ReadAllText(file).Replace("[x 0x80 0x80]", " ");
            var rg = new Regex(messagePattern);
            var matches = rg.Matches(text);
            var messages = new Dictionary<string, string>();
            foreach (Match match in matches)
                messages[match.Groups[1].Value] = match.Groups[2].Value;
            return messages;
        }
        catch (Exception e) {
            ParallelLogger.Log($"[ERROR] Error reading {file}: {e.Message}. Cancelling {fileType} merging");
        }
        return null;
    }

    /// <summary>
    /// Text-level merge of two MSG files against an original, then recompile.
    /// Used for BMD and PM1 merging.
    /// </summary>
    public static bool MergeFiles(string game, string[] files, Dictionary<string, string>[] messages,
        Dictionary<string, string> ogMessages, string? language, string modName) {
        var changedMessages = new Dictionary<string, string>();
        foreach (var ogMessage in ogMessages) {
            foreach (var messageArr in messages) {
                if (messageArr.TryGetValue(ogMessage.Key, out string? messageContent)) {
                    if (messageContent != ogMessage.Value) {
                        changedMessages.Remove(ogMessage.Key);
                        changedMessages[ogMessage.Key] = messageContent;
                    }
                }
            }
        }

        // Get any completely new messages from the lower priority file
        foreach (var m in messages[0]) {
            if (!ogMessages.ContainsKey(m.Key) && !messages[1].ContainsKey(m.Key))
                changedMessages[m.Key] = m.Value;
        }

        if (changedMessages.Count <= 0)
            return false;

        string msgFile = Path.ChangeExtension(files[1], "msg");
        string fileContent;
        try { fileContent = File.ReadAllText(msgFile); }
        catch (Exception e) {
            ParallelLogger.Log($"[ERROR] Error reading {msgFile}: {e.Message}");
            return false;
        }

        var newLine = fileContent.Contains("\r\n") ? "\r\n" : "\n";
        foreach (var message in changedMessages) {
            if (!ogMessages.TryGetValue(message.Key, out string? ogMessage))
                fileContent += $"{message.Key}{newLine}{message.Value}{newLine}";
            else
                fileContent = fileContent.Replace($"{message.Key}{newLine}{ogMessage}", $"{message.Key}{newLine}{message.Value}");
        }

        try { File.WriteAllText(msgFile, fileContent); }
        catch (Exception e) {
            ParallelLogger.Log($"[ERROR] Error writing changes to {msgFile}: {e.Message}");
            return false;
        }
        return Compile(msgFile, files[1], game, language, modName);
    }

    public static long MergeWorkOf(List<string> modList, string pattern, string game) => modList.SelectMany(mod => FileManagement.FindFiles(mod, pattern).Select(file => GetRelativePath(file, mod, game))).GroupBy(file => file, StringComparer.OrdinalIgnoreCase).Sum(group => group.Count() - 1) * BuildProgress.ScriptWork;

    public static void MergeWithPrevious(MergedScripts merged, string previousFile, string file, string ogPath, string game, string? language, string modName, Func<string, Dictionary<string, string>?> getMessages) {
        var copies = new[] { previousFile, file, ogPath }.Select(source => MergedScripts.CopyFile(source, Path.Combine(merged.AddFolder(), Path.GetFileName(source)))).ToArray();
        var messages = copies.Select(getMessages).OfType<Dictionary<string, string>>().ToArray();
        if (messages.Length == copies.Length && MergeFiles(game, copies[..2], messages[..2], messages[2], language, modName))
            merged.Add(file, copies[1]);
    }

    /// <summary>
    /// Restore .*.back files to their original names.
    /// </summary>
    public static void RestoreBackups(List<string> modList) {
        foreach (string modDir in modList) {
            string[] bakFiles = Directory.GetFiles(modDir, "*.*.back", SearchOption.AllDirectories);
            foreach (string file in bakFiles) {
                string newFile = file[..^5]; // Remove ".back"
                if (File.Exists(newFile))
                    File.Delete(newFile);
                File.Move(file, newFile);
            }
        }
    }
}
