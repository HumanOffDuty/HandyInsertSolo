using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace HandyInsertSolo
{
    // Only explicitly supported shortcuts can be selected or loaded from disk.
    internal sealed class ButtonChoice
    {
        internal readonly int Code;
        internal readonly string Name;

        private ButtonChoice(int code, string name)
        {
            Code = code;
            Name = name;
        }

        public override string ToString() { return Name; }

        internal static readonly ButtonChoice Insert = new ButtonChoice(0x2D, "Insert");
        internal static readonly ButtonChoice[] All = Choices().ToArray();

        internal static ButtonChoice FromCode(int code)
        {
            foreach (ButtonChoice item in All)
                if (item.Code == code) return item;
            return null;
        }

        private static List<ButtonChoice> Choices()
        {
            var items = new List<ButtonChoice> { Insert };
            items.Add(new ButtonChoice(0x13, "Pause")); // VK_PAUSE (P/B)
            for (int i = 1; i <= 24; i++) items.Add(new ButtonChoice(0x6F + i, "F" + i));
            items.Add(new ButtonChoice(0x24, "Home"));
            items.Add(new ButtonChoice(0x23, "End"));
            items.Add(new ButtonChoice(0x21, "Page Up"));
            items.Add(new ButtonChoice(0x22, "Page Down"));
            items.Add(new ButtonChoice(0x2E, "Delete"));
            items.Add(new ButtonChoice(0x91, "Scroll Lock"));
            items.Add(new ButtonChoice(0x5D, "Menu"));
            items.Add(new ButtonChoice(0x1D, "無変換"));
            items.Add(new ButtonChoice(0x1C, "変換"));
            for (int i = 0; i <= 9; i++) items.Add(new ButtonChoice(0x60 + i, "Num " + i));
            items.Add(new ButtonChoice(0x6A, "Num *"));
            items.Add(new ButtonChoice(0x6B, "Num +"));
            items.Add(new ButtonChoice(0x6D, "Num -"));
            items.Add(new ButtonChoice(0x6E, "Num ."));
            items.Add(new ButtonChoice(0x6F, "Num /"));
            items.Add(new ButtonChoice(0x25, "Left"));
            items.Add(new ButtonChoice(0x26, "Up"));
            items.Add(new ButtonChoice(0x27, "Right"));
            items.Add(new ButtonChoice(0x28, "Down"));
            items.Add(new ButtonChoice(0x20, "Space"));
            items.Add(new ButtonChoice(0x09, "Tab"));
            items.Add(new ButtonChoice(0x08, "Backspace"));
            items.Add(new ButtonChoice(0x0D, "Enter"));
            for (char c = 'A'; c <= 'Z'; c++) items.Add(new ButtonChoice(c, c.ToString()));
            for (char c = '0'; c <= '9'; c++) items.Add(new ButtonChoice(c, c.ToString()));
            return items;
        }
    }

    internal sealed class SoloSettings
    {
        internal const int MaxGraceMs = 10000;
        internal const string FileName = "HandyInsertSolo.ini";
        internal static readonly SoloSettings Default = new SoloSettings(ButtonChoice.Insert, 800);
        internal readonly ButtonChoice Button;
        internal readonly int GraceMs;

        internal SoloSettings(ButtonChoice button, int graceMs)
        {
            if (button == null) throw new ArgumentNullException("button");
            if (graceMs < 0 || graceMs > MaxGraceMs) throw new ArgumentOutOfRangeException("graceMs");
            Button = button;
            GraceMs = graceMs;
        }

        internal static SoloSettings Load(string path, out string warning)
        {
            warning = null;
            try
            {
                string[] lines = File.ReadAllLines(path);
                if (lines.Length == 2 && lines[0].StartsWith("Button=", StringComparison.Ordinal) &&
                    lines[1].StartsWith("GraceMs=", StringComparison.Ordinal))
                {
                    ButtonChoice button = Array.Find(ButtonChoice.All,
                        item => string.Equals(item.Name, lines[0].Substring(7), StringComparison.OrdinalIgnoreCase));
                    int grace;
                    if (button != null && int.TryParse(lines[1].Substring(8), NumberStyles.None,
                        CultureInfo.InvariantCulture, out grace) && grace >= 0 && grace <= MaxGraceMs)
                        return new SoloSettings(button, grace);
                }
            }
            catch (FileNotFoundException) { return Default; }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
            warning = "設定を読み込めません。初期値の Insert・800 ms で起動しました。";
            return Default;
        }

        internal void Save(string path)
        {
            // Publish both fields together, keeping the last good file if the write fails.
            string temp = path + ".tmp";
            try
            {
                File.WriteAllLines(temp, new[] {
                    "Button=" + Button.Name, "GraceMs=" + GraceMs.ToString(CultureInfo.InvariantCulture)
                });
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
