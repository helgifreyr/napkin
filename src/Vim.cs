using System;
using System.Collections.Generic;
using System.Text;

namespace Napkin
{
    enum VimMode { Normal, Insert, Visual, VisualLine, Search }

    struct Snap
    {
        public readonly string Text;
        public readonly int Caret;
        public Snap(string text, int caret) { Text = text; Caret = caret; }
    }

    /// Multi-level undo for the notes box (the Windows text box only remembers one step).
    /// Stores whole-text snapshots at "checkpoints"; a checkpoint with unchanged text is ignored.
    class UndoHistory
    {
        const int MaxSteps = 500;
        const long MaxChars = 20 * 1000 * 1000;

        readonly List<Snap> undo = new List<Snap>();
        readonly List<Snap> redo = new List<Snap>();
        Snap last = new Snap("", 0);

        public void Reset(string text, int caret)
        {
            undo.Clear();
            redo.Clear();
            last = new Snap(text, caret);
        }

        public void Checkpoint(string text, int caret)
        {
            if (text == last.Text) return;
            undo.Add(last);
            redo.Clear();
            last = new Snap(text, caret);
            long total = 0;
            foreach (Snap s in undo) total += s.Text.Length;
            while (undo.Count > MaxSteps || (total > MaxChars && undo.Count > 1))
            {
                total -= undo[0].Text.Length;
                undo.RemoveAt(0);
            }
        }

        public bool Undo(string text, int caret, out Snap result)
        {
            Checkpoint(text, caret);
            if (undo.Count == 0) { result = last; return false; }
            Snap prev = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            redo.Add(last);
            result = new Snap(prev.Text, FirstDiff(prev.Text, last.Text));
            last = prev;
            return true;
        }

        public bool Redo(string text, int caret, out Snap result)
        {
            Checkpoint(text, caret);
            if (redo.Count == 0) { result = last; return false; }
            Snap next = redo[redo.Count - 1];
            redo.RemoveAt(redo.Count - 1);
            undo.Add(last);
            result = new Snap(next.Text, FirstDiff(last.Text, next.Text));
            last = next;
            return true;
        }

        /// The cursor goes where the change starts, like Vim.
        static int FirstDiff(string a, string b)
        {
            int n = Math.Min(a.Length, b.Length), i = 0;
            while (i < n && a[i] == b[i]) i++;
            if (i > 0 && i < a.Length && a[i] == '\n' && a[i - 1] == '\r') i--;
            return i;
        }
    }

    /// A small Vim: modes, motions, operators, text objects, registers, search, counts, undo and '.'.
    /// It works on a plain string plus a cursor, so it can be tested without any UI.
    /// Lines end in "\r\n" (what the Windows text box uses); a lone "\n" is tolerated.
    class VimEngine
    {
        const string NL = "\r\n";

        enum MotionKind { Exclusive, Inclusive, Linewise }
        enum Parse { Done, Incomplete, Invalid }

        struct Range
        {
            public int Start, End; // End is exclusive; for linewise ranges they cover whole lines incl. the last newline
            public bool Linewise;
            public Range(int s, int e, bool lw) { Start = s; End = e; Linewise = lw; }
        }

        public string Text { get; private set; }
        public int Cursor { get; private set; }
        public int Anchor { get; private set; }
        public VimMode Mode { get; private set; }
        /// A short message for the status line ("not found: foo"); cleared by the next key.
        public string Message { get; private set; }

        /// Optional hooks the app plugs in: the system clipboard, and on-screen line movement for gj/gk.
        public Func<string> GetClipboard;
        public Action<string> SetClipboard;
        public Func<int, int, int> MoveScreenLine; // (position, +1/-1) -> new position, or -1

        readonly UndoHistory history;
        readonly List<string> pending = new List<string>();
        string register = "";
        bool registerLinewise;
        string lastClipboardSet;
        int wantCol = -1; // column j/k aim for; int.MaxValue = end of line

        List<string> lastChange; // keys of the last change, for '.'
        string lastInsert = "";
        bool replaying;
        int insertStart;
        string insertBase;

        string searchBuf = "", lastSearch;
        bool searchForward = true, lastSearchForward = true;
        VimMode searchReturn;

        string lastFind; // e.g. "f" + char, for ; and ,

        public VimEngine(UndoHistory history)
        {
            this.history = history;
            Text = "";
        }

        // ---- Syncing with the text box -------------------------------------------------

        /// Takes over text and cursor from outside (loading notes, undo, edits made without Vim) in normal mode.
        public void Load(string text, int cursor)
        {
            Text = text ?? "";
            Cursor = cursor;
            pending.Clear();
            Mode = VimMode.Normal;
            ClampNormal();
            wantCol = -1;
        }

        public void MoveTo(int cursor)
        {
            Cursor = cursor;
            if (Mode == VimMode.Visual || Mode == VimMode.VisualLine) Mode = VimMode.Normal;
            if (Mode != VimMode.Insert) ClampNormal();
            wantCol = -1;
        }

        /// A mouse selection becomes a visual selection.
        public void SelectVisual(int anchor, int cursor)
        {
            Mode = VimMode.Visual;
            Anchor = Math.Max(0, Math.Min(anchor, Text.Length));
            Cursor = Math.Max(0, Math.Min(cursor, Text.Length));
            pending.Clear();
        }

        /// In insert mode the text box does the typing; this hands its state back before <Esc>.
        public void SyncInsert(string text, int caret)
        {
            Text = text;
            Cursor = caret;
        }

        /// What the text box should select: a one-character block in normal mode, the selection in visual mode.
        public void GetSelection(out int start, out int length)
        {
            VimMode m = Mode == VimMode.Search ? searchReturn : Mode;
            if (m == VimMode.Visual || m == VimMode.VisualLine)
            {
                Range r = VisualRange();
                start = r.Start;
                length = r.End - r.Start;
                if (m == VimMode.VisualLine && length > 0) length -= NewlineLengthBefore(r.End);
                return;
            }
            start = Cursor;
            length = (m == VimMode.Normal && Cursor < Text.Length && Text[Cursor] != '\r' && Text[Cursor] != '\n') ? 1 : 0;
        }

        public string Status
        {
            get
            {
                if (Mode == VimMode.Search) return (searchForward ? "/" : "?") + searchBuf;
                if (Message != null) return Message;
                string m = Mode == VimMode.Insert ? "-- INSERT --"
                         : Mode == VimMode.Visual ? "-- VISUAL --"
                         : Mode == VimMode.VisualLine ? "-- VISUAL LINE --" : "";
                string p = string.Concat(pending.ToArray());
                return p.Length == 0 ? m : (m.Length == 0 ? p : m + "  " + p);
            }
        }

        // ---- Input -----------------------------------------------------------------------

        /// Feeds one key: a single character, or a name like "<Esc>", "<CR>", "<BS>", "<Del>", "<C-r>",
        /// "<Left>", "<Right>", "<Up>", "<Down>", "<Home>", "<End>".
        /// Returns false only for <Esc> in normal mode with nothing pending (the app hides the napkin then).
        public bool Key(string k)
        {
            Message = null;
            switch (Mode)
            {
                case VimMode.Insert:
                    InsertKey(k);
                    return true;
                case VimMode.Search:
                    SearchKey(k);
                    return true;
            }
            if (k == "<Esc>" && Mode == VimMode.Normal && pending.Count == 0) return false;
            pending.Add(Translate(k));
            Parse r = (Mode == VimMode.Normal) ? RunNormal() : RunVisual();
            if (r != Parse.Incomplete) pending.Clear();
            return true;
        }

        /// Types text as if in insert mode (tests, and '.' replays).
        public void Type(string s)
        {
            foreach (char c in s)
                InsertKey(c == '\n' ? "<CR>" : c.ToString());
        }

        string Translate(string k)
        {
            bool visual = Mode != VimMode.Normal;
            switch (k)
            {
                case "<Left>": return "h";
                case "<Right>": return "l";
                case "<Up>": return "k";
                case "<Down>": return "j";
                case "<Home>": return "0";
                case "<End>": return "$";
                case "<BS>": return "h";
                case "<CR>": return "+";
                case "<Del>": return visual ? "d" : "x";
            }
            return k;
        }

        // ---- Insert mode (driven here only for tests and '.'; in the app the text box types) ----

        void EnterInsert()
        {
            Mode = VimMode.Insert;
            insertStart = Cursor;
            insertBase = Text;
            wantCol = -1;
            if (replaying)
            {
                Type(lastInsert);
                ExitInsert();
            }
        }

        void InsertKey(string k)
        {
            switch (k)
            {
                case "<Esc>": ExitInsert(); return;
                case "<CR>": Insert(Cursor, NL); Cursor += NL.Length; return;
                case "<BS>":
                    if (Cursor == 0) return;
                    int n = NewlineLengthBefore(Cursor);
                    if (n == 0) n = 1;
                    Text = Text.Remove(Cursor - n, n);
                    Cursor -= n;
                    return;
                case "<Left>": if (Cursor > LineStart(Cursor)) Cursor--; return;
                case "<Right>": if (Cursor < ContentEnd(Cursor)) Cursor++; return;
            }
            if (k.Length == 1) { Insert(Cursor, k); Cursor++; }
        }

        void ExitInsert()
        {
            // Remember what was typed, so '.' can repeat it.
            if (insertBase == null) insertBase = Text;
            string pre = insertBase.Substring(0, Math.Min(insertStart, insertBase.Length));
            string post = insertBase.Substring(Math.Min(insertStart, insertBase.Length));
            if (Text.Length >= insertBase.Length && Text.StartsWith(pre, StringComparison.Ordinal) && Text.EndsWith(post, StringComparison.Ordinal))
                lastInsert = Text.Substring(pre.Length, Text.Length - insertBase.Length);
            else
                lastInsert = "";
            Mode = VimMode.Normal;
            if (Cursor > LineStart(Cursor)) Cursor--;
            ClampNormal();
            Commit();
        }

        // ---- Normal mode -----------------------------------------------------------------

        static readonly string Changes = "dcxXsSDCpPoOiaIAJr~";

        Parse RunNormal()
        {
            int i = 0;
            int count = ReadCount(pending, ref i);
            if (i >= pending.Count) return Parse.Incomplete;
            string k = pending[i];
            int n = Math.Max(1, count);
            if (k == "<Esc>") return Parse.Done;

            Parse result = NormalCommand(k, i, count, n);
            if (result == Parse.Done)
            {
                if (!replaying && k.Length == 1 && Changes.IndexOf(k[0]) >= 0)
                    lastChange = new List<string>(pending);
                if (Mode != VimMode.Insert) Commit();
            }
            return result;
        }

        Parse NormalCommand(string k, int i, int count, int n)
        {
            switch (k)
            {
                case "d": case "c": case "y":
                    return Operator(k, n, pending, i + 1);
                case "x": return Alias(k, n, "l");
                case "X": return Alias("d", n, "h");
                case "s": return Alias("c", n, "l");
                case "S": return Alias("c", n, "c");
                case "D": return Alias("d", n, "$");
                case "C": return Alias("c", n, "$");
                case "Y": return Alias("y", n, "y");

                case "i": EnterInsert(); return Parse.Done;
                case "a":
                    if (ContentEnd(Cursor) > LineStart(Cursor)) Cursor++;
                    EnterInsert();
                    return Parse.Done;
                case "I": Cursor = FirstNonBlank(LineStart(Cursor)); EnterInsert(); return Parse.Done;
                case "A": Cursor = ContentEnd(Cursor); EnterInsert(); return Parse.Done;
                case "o":
                {
                    string indent = Indent(Cursor);
                    int at = ContentEnd(Cursor);
                    Insert(at, NL + indent);
                    Cursor = at + NL.Length + indent.Length;
                    EnterInsert();
                    return Parse.Done;
                }
                case "O":
                {
                    string indent = Indent(Cursor);
                    int at = LineStart(Cursor);
                    Insert(at, indent + NL);
                    Cursor = at + indent.Length;
                    EnterInsert();
                    return Parse.Done;
                }

                case "p": Put(true, n); return Parse.Done;
                case "P": Put(false, n); return Parse.Done;
                case "J": Join(Math.Max(2, n)); return Parse.Done;
                case "~": ToggleCase(n); return Parse.Done;
                case "r":
                    if (i + 1 >= pending.Count) return Parse.Incomplete;
                    return Replace(pending[i + 1], n) ? Parse.Done : Parse.Invalid;

                case "u":
                    for (int j = 0; j < n; j++) if (!UndoStep(false)) break;
                    return Parse.Done;
                case "<C-r>":
                    for (int j = 0; j < n; j++) if (!UndoStep(true)) break;
                    return Parse.Done;
                case ".":
                    Repeat(count);
                    return Parse.Done;

                case "v": Mode = VimMode.Visual; Anchor = Cursor; return Parse.Done;
                case "V": Mode = VimMode.VisualLine; Anchor = Cursor; return Parse.Done;
                case "/": case "?":
                    StartSearch(k == "/");
                    return Parse.Done;
            }

            int target;
            MotionKind kind;
            Parse pr = ParseMotion(pending, i, count, out target, out kind);
            if (pr != Parse.Done) return pr;
            if (target < 0) return Parse.Invalid;
            Cursor = target;
            ClampNormal();
            return Parse.Done;
        }

        Parse Alias(string op, int n, string motion)
        {
            var t = new List<string> { motion };
            if (op == "x") op = "d";
            return Operator(op, n, t, 0);
        }

        Parse Operator(string op, int n, List<string> t, int j)
        {
            int count2 = ReadCount(t, ref j);
            if (j >= t.Count) return Parse.Incomplete;
            int total = n * Math.Max(1, count2);
            int rawCount = (n > 1 || count2 > 0) ? total : 0;
            string m = t[j];
            Range r;

            if (m == op)
            {
                // dd, cc, yy: whole lines
                int last = Cursor;
                for (int k = 1; k < total; k++)
                {
                    int next = NextLineStart(last);
                    if (next < 0) break;
                    last = next;
                }
                r = LinesRange(Cursor, last);
            }
            else if (m == "i" || m == "a")
            {
                if (j + 1 >= t.Count) return Parse.Incomplete;
                if (!TextObject(m == "a", t[j + 1], out r)) return Parse.Invalid;
            }
            else
            {
                // cw on a word acts like ce (Vim's special case)
                if (op == "c" && (m == "w" || m == "W") && Cursor < Text.Length && Cls(Cursor, false) != 0)
                    m = m == "w" ? "e" : "E";
                var mt = new List<string>(t);
                mt[j] = m;
                int target;
                MotionKind kind;
                Parse pr = ParseMotion(mt, j, rawCount, out target, out kind);
                if (pr != Parse.Done) return pr;
                if (target < 0) return Parse.Invalid;
                r = ToRange(Cursor, target, kind);
            }
            ApplyOperator(op, r);
            return Parse.Done;
        }

        Range ToRange(int from, int to, MotionKind kind)
        {
            int a = Math.Min(from, to), b = Math.Max(from, to);
            if (kind == MotionKind.Linewise) return LinesRange(a, b);
            if (kind == MotionKind.Inclusive)
            {
                b = Math.Min(b + 1, Text.Length);
                if (b < Text.Length && Text[b] == '\n' && Text[b - 1] == '\r') b++;
                return new Range(a, b, false);
            }
            // Exclusive motion that ends at the start of a later line stops at the end of the previous one (dw on the last word).
            if (b > a && b == LineStart(b) && LineStart(a) < LineStart(b))
            {
                int prevEnd = ContentEnd(b - 1);
                if (prevEnd > a) b = prevEnd;
            }
            return new Range(a, b, false);
        }

        Range LinesRange(int a, int b)
        {
            int s = LineStart(a);
            int next = NextLineStart(b);
            return new Range(s, next < 0 ? Text.Length : next, true);
        }

        void ApplyOperator(string op, Range r)
        {
            if (r.End <= r.Start && !r.Linewise)
            {
                if (op == "c") EnterInsert();
                return;
            }
            string piece = Text.Substring(r.Start, r.End - r.Start);
            SetRegister(piece, r.Linewise);
            switch (op)
            {
                case "y":
                    if (r.Linewise) { if (Cursor > r.Start && LineStart(Cursor) != r.Start) Cursor = r.Start; }
                    else Cursor = r.Start;
                    ClampNormal();
                    break;
                case "d":
                    if (r.Linewise) DeleteLines(r);
                    else { Text = Text.Remove(r.Start, r.End - r.Start); Cursor = r.Start; ClampNormal(); }
                    break;
                case "c":
                    if (r.Linewise)
                    {
                        // Empty the lines but keep one, with the first line's indentation.
                        string indent = Indent(r.Start);
                        int end = r.End - NewlineLengthBefore(r.End);
                        Text = Text.Remove(r.Start, end - r.Start).Insert(r.Start, indent);
                        Cursor = r.Start + indent.Length;
                    }
                    else
                    {
                        Text = Text.Remove(r.Start, r.End - r.Start);
                        Cursor = r.Start;
                    }
                    EnterInsert();
                    break;
            }
        }

        void DeleteLines(Range r)
        {
            int start = r.Start, end = r.End;
            bool lastLine = end == Text.Length && NewlineLengthBefore(end) == 0;
            if (lastLine && start > 0) start -= NewlineLengthBefore(start); // take the newline above instead
            Text = Text.Remove(start, end - start);
            Cursor = FirstNonBlank(LineStart(Math.Min(start, Text.Length)));
            if (lastLine && start > 0) Cursor = FirstNonBlank(LineStart(Math.Max(0, start - 1)));
            ClampNormal();
        }

        // ---- Visual mode -----------------------------------------------------------------

        Parse RunVisual()
        {
            int i = 0;
            int count = ReadCount(pending, ref i);
            if (i >= pending.Count) return Parse.Incomplete;
            string k = pending[i];
            bool line = Mode == VimMode.VisualLine;

            switch (k)
            {
                case "<Esc>": Mode = VimMode.Normal; ClampNormal(); return Parse.Done;
                case "v": Mode = line ? VimMode.Visual : VimMode.Normal; if (Mode == VimMode.Normal) ClampNormal(); return Parse.Done;
                case "V": Mode = line ? VimMode.Normal : VimMode.VisualLine; if (Mode == VimMode.Normal) ClampNormal(); return Parse.Done;
                case "o": { int t = Anchor; Anchor = Cursor; Cursor = t; return Parse.Done; }
                case "d": case "x": return VisualOperator("d", line);
                case "X": case "D": return VisualOperator("d", true);
                case "y": return VisualOperator("y", line);
                case "Y": return VisualOperator("y", true);
                case "c": case "s": return VisualOperator("c", line);
                case "C": case "S": case "R": return VisualOperator("c", true);
                case "p": case "P": VisualPut(); return Parse.Done;
                case "~": case "u": case "U": VisualCase(k); return Parse.Done;
                case "J":
                {
                    Range r = VisualRange();
                    int lines = CountNewlines(r.Start, Math.Max(r.Start, r.End - 1)) + 1;
                    Cursor = Math.Min(Anchor, Cursor);
                    Mode = VimMode.Normal;
                    Join(Math.Max(2, lines));
                    Commit();
                    return Parse.Done;
                }
                case "i": case "a":
                {
                    if (i + 1 >= pending.Count) return Parse.Incomplete;
                    Range r;
                    if (!TextObject(k == "a", pending[i + 1], out r)) return Parse.Invalid;
                    if (r.Linewise) Mode = VimMode.VisualLine;
                    Anchor = r.Start;
                    Cursor = Math.Max(r.Start, r.End - 1 - (r.Linewise ? NewlineLengthBefore(r.End) : 0));
                    return Parse.Done;
                }
                case "/": case "?":
                    StartSearch(k == "/");
                    return Parse.Done;
            }

            int target;
            MotionKind kind;
            Parse pr = ParseMotion(pending, i, count, out target, out kind);
            if (pr != Parse.Done) return pr;
            if (target < 0) return Parse.Invalid;
            Cursor = Math.Min(target, Math.Max(0, Text.Length - 1));
            return Parse.Done;
        }

        Range VisualRange()
        {
            int a = Math.Min(Anchor, Cursor), b = Math.Max(Anchor, Cursor);
            a = Math.Min(a, Text.Length);
            b = Math.Min(b, Text.Length);
            if (Mode == VimMode.VisualLine || (Mode == VimMode.Search && searchReturn == VimMode.VisualLine))
                return LinesRange(a, b);
            int end = Math.Min(b + 1, Text.Length);
            if (end < Text.Length && Text[end] == '\n' && Text[end - 1] == '\r') end++;
            return new Range(a, end, false);
        }

        Parse VisualOperator(string op, bool linewise)
        {
            Range r = VisualRange();
            if (linewise && !r.Linewise) r = LinesRange(r.Start, Math.Max(r.Start, r.End - 1));
            Mode = VimMode.Normal;
            Cursor = r.Start;
            ApplyOperator(op, r);
            if (Mode != VimMode.Insert) Commit();
            return Parse.Done;
        }

        void VisualPut()
        {
            string reg;
            bool lw;
            GetRegister(out reg, out lw);
            Range r = VisualRange();
            Mode = VimMode.Normal;
            string piece = Text.Substring(r.Start, r.End - r.Start);
            if (r.Linewise)
            {
                int end = r.End - NewlineLengthBefore(r.End);
                Text = Text.Remove(r.Start, end - r.Start).Insert(r.Start, reg);
                Cursor = FirstNonBlank(r.Start);
            }
            else
            {
                string ins = lw ? NL + reg + NL : reg;
                Text = Text.Remove(r.Start, r.End - r.Start).Insert(r.Start, ins);
                Cursor = lw ? r.Start + NL.Length : r.Start + Math.Max(0, ins.Length - 1);
            }
            SetRegister(piece, r.Linewise);
            ClampNormal();
            Commit();
        }

        void VisualCase(string k)
        {
            Range r = VisualRange();
            var sb = new StringBuilder(Text);
            for (int p = r.Start; p < r.End; p++)
            {
                char c = sb[p];
                sb[p] = k == "u" ? char.ToLower(c) : k == "U" ? char.ToUpper(c)
                      : char.IsUpper(c) ? char.ToLower(c) : char.ToUpper(c);
            }
            Text = sb.ToString();
            Mode = VimMode.Normal;
            Cursor = r.Start;
            ClampNormal();
            Commit();
        }

        // ---- Motions -------------------------------------------------------------------

        /// Parses the motion at t[j]. target is -1 when the motion can't move (e.g. f with no match).
        Parse ParseMotion(List<string> t, int j, int count, out int target, out MotionKind kind)
        {
            int n = Math.Max(1, count);
            int p = Cursor;
            target = -1;
            kind = MotionKind.Exclusive;
            string k = t[j];
            bool keepCol = false;

            switch (k)
            {
                case "h":
                    target = Math.Max(LineStart(p), p - n);
                    break;
                case "l":
                    target = Math.Min(ContentEnd(p), p + n);
                    break;
                case " ":
                    target = Math.Min(Text.Length, p + n);
                    break;
                case "j": case "k":
                {
                    int q = p;
                    for (int c = 0; c < n; c++)
                    {
                        int next = k == "j" ? NextLineStart(q) : PrevLineStart(q);
                        if (next < 0) { if (c == 0) return Done(out target, -1); break; }
                        q = next;
                    }
                    if (wantCol < 0) wantCol = p - LineStart(p);
                    target = AtColumn(q, wantCol);
                    kind = MotionKind.Linewise;
                    keepCol = true;
                    break;
                }
                case "+": case "-":
                {
                    int q = p;
                    for (int c = 0; c < n; c++)
                    {
                        int next = k == "+" ? NextLineStart(q) : PrevLineStart(q);
                        if (next < 0) { if (c == 0) return Done(out target, -1); break; }
                        q = next;
                    }
                    target = FirstNonBlank(q);
                    kind = MotionKind.Linewise;
                    break;
                }
                case "w": case "W":
                    target = p;
                    for (int c = 0; c < n; c++) target = NextWordStart(target, k == "W");
                    break;
                case "b": case "B":
                    target = p;
                    for (int c = 0; c < n; c++) target = PrevWordStart(target, k == "B");
                    break;
                case "e": case "E":
                    target = p;
                    for (int c = 0; c < n; c++) target = WordEnd(target, k == "E");
                    kind = MotionKind.Inclusive;
                    break;
                case "0":
                    target = LineStart(p);
                    break;
                case "^":
                    target = FirstNonBlank(LineStart(p));
                    break;
                case "$":
                {
                    int q = p;
                    for (int c = 1; c < n; c++) { int next = NextLineStart(q); if (next < 0) break; q = next; }
                    int ce = ContentEnd(q);
                    target = Math.Max(LineStart(q), ce - 1);
                    kind = ce > LineStart(q) ? MotionKind.Inclusive : MotionKind.Exclusive;
                    wantCol = int.MaxValue;
                    keepCol = true;
                    break;
                }
                case "G":
                    target = FirstNonBlank(count > 0 ? LineAt(count - 1) : LineStart(Text.Length));
                    kind = MotionKind.Linewise;
                    break;
                case "g":
                    if (j + 1 >= t.Count) return Parse.Incomplete;
                    switch (t[j + 1])
                    {
                        case "g":
                            target = FirstNonBlank(LineAt(count > 0 ? count - 1 : 0));
                            kind = MotionKind.Linewise;
                            break;
                        case "j": case "k":
                        {
                            int q = p;
                            for (int c = 0; c < n; c++)
                            {
                                int next = MoveScreenLine != null ? MoveScreenLine(q, t[j + 1] == "j" ? 1 : -1)
                                         : (t[j + 1] == "j" ? NextLineStart(q) : PrevLineStart(q));
                                if (next < 0) break;
                                q = next;
                            }
                            target = q;
                            break;
                        }
                        default:
                            return Parse.Invalid;
                    }
                    break;
                case "f": case "F": case "t": case "T":
                    if (j + 1 >= t.Count) return Parse.Incomplete;
                    if (t[j + 1].Length != 1) return Parse.Invalid;
                    lastFind = k + t[j + 1];
                    target = Find(k, t[j + 1][0], p, n);
                    kind = (k == "f" || k == "t") ? MotionKind.Inclusive : MotionKind.Exclusive;
                    break;
                case ";": case ",":
                {
                    if (lastFind == null) return Done(out target, -1);
                    string f = lastFind.Substring(0, 1);
                    if (k == ",") f = f == "f" ? "F" : f == "F" ? "f" : f == "t" ? "T" : "t";
                    // ; after t/T must not get stuck on the char right next to the cursor
                    int start = p;
                    if (f == "t" && p + 1 < Text.Length && Text[p + 1] == lastFind[1]) start = p + 1;
                    if (f == "T" && p - 1 >= 0 && Text[p - 1] == lastFind[1]) start = p - 1;
                    target = Find(f, lastFind[1], start, n);
                    kind = (f == "f" || f == "t") ? MotionKind.Inclusive : MotionKind.Exclusive;
                    break;
                }
                case "}":
                    target = p;
                    for (int c = 0; c < n; c++) target = NextParagraph(target);
                    break;
                case "{":
                    target = p;
                    for (int c = 0; c < n; c++) target = PrevParagraph(target);
                    break;
                case "n": case "N":
                    if (lastSearch == null) { Message = "no previous search"; return Done(out target, -1); }
                    target = p;
                    for (int c = 0; c < n; c++)
                    {
                        int q = SearchFrom(lastSearch, target, (k == "n") == lastSearchForward);
                        if (q < 0) break;
                        target = q;
                    }
                    if (target == p) target = -1;
                    break;
                case "*": case "#":
                {
                    int ws, we;
                    if (!WordAt(p, out ws, out we)) return Done(out target, -1);
                    lastSearch = Text.Substring(ws, we - ws);
                    lastSearchForward = k == "*";
                    target = SearchFrom(lastSearch, k == "*" ? we - 1 : ws, lastSearchForward);
                    if (target >= 0) Message = (k == "*" ? "/" : "?") + lastSearch;
                    break;
                }
                default:
                    return Parse.Invalid;
            }
            if (!keepCol) wantCol = -1;
            return Parse.Done;
        }

        static Parse Done(out int target, int value) { target = value; return Parse.Done; }

        int AtColumn(int lineStart, int col)
        {
            int ce = ContentEnd(lineStart);
            if (col == int.MaxValue) return Math.Max(lineStart, ce - 1);
            return Math.Min(lineStart + col, Math.Max(lineStart, ce - 1));
        }

        /// f/t/F/T: the n-th occurrence of ch on this line after (or before) p.
        int Find(string kind, char ch, int p, int n)
        {
            int ls = LineStart(p), ce = ContentEnd(p), q = p;
            bool forward = kind == "f" || kind == "t";
            for (int c = 0; c < n; c++)
            {
                int found = -1;
                if (forward) { for (int x = q + 1; x < ce; x++) if (Text[x] == ch) { found = x; break; } }
                else { for (int x = q - 1; x >= ls; x--) if (Text[x] == ch) { found = x; break; } }
                if (found < 0) return -1;
                q = found;
            }
            if (kind == "t") return q - 1;
            if (kind == "T") return q + 1;
            return q;
        }

        int Cls(int p, bool big)
        {
            char c = Text[p];
            if (char.IsWhiteSpace(c)) return 0;
            if (big) return 1;
            return (char.IsLetterOrDigit(c) || c == '_') ? 2 : 1;
        }

        bool EmptyLineAt(int p)
        {
            return p <= Text.Length && LineStart(p) == p && ContentEnd(p) == p;
        }

        int NextWordStart(int p, bool big)
        {
            int len = Text.Length;
            if (p >= len) return len;
            int c = Cls(p, big);
            if (c != 0) while (p < len && Cls(p, big) == c) p++;
            while (p < len && Cls(p, big) == 0)
            {
                if (Text[p] == '\n')
                {
                    p++;
                    if (p < len && EmptyLineAt(p)) return p;
                    continue;
                }
                p++;
            }
            return p;
        }

        int PrevWordStart(int p, bool big)
        {
            if (p <= 0) return 0;
            p--;
            while (p > 0 && Cls(p, big) == 0)
            {
                if (EmptyLineAt(p)) return p;
                p--;
            }
            if (Cls(p, big) == 0) return p;
            int c = Cls(p, big);
            while (p > 0 && Cls(p - 1, big) == c) p--;
            return p;
        }

        int WordEnd(int p, bool big)
        {
            int len = Text.Length;
            if (p >= len - 1) return Math.Max(0, len - 1);
            p++;
            while (p < len && Cls(p, big) == 0) p++;
            if (p >= len) return len - 1;
            int c = Cls(p, big);
            while (p + 1 < len && Cls(p + 1, big) == c) p++;
            return p;
        }

        bool BlankLine(int ls)
        {
            int ce = ContentEnd(ls);
            for (int x = ls; x < ce; x++) if (!char.IsWhiteSpace(Text[x])) return false;
            return true;
        }

        int NextParagraph(int p)
        {
            int q = LineStart(p);
            // skip blank lines, then non-blank lines; stop on the first blank line after them
            while (BlankLine(q)) { int nx = NextLineStart(q); if (nx < 0) return Text.Length; q = nx; }
            while (!BlankLine(q)) { int nx = NextLineStart(q); if (nx < 0) return Text.Length; q = nx; }
            return q;
        }

        int PrevParagraph(int p)
        {
            int q = LineStart(p);
            bool startBlank = BlankLine(q);
            int pv = PrevLineStart(q);
            if (pv < 0) return 0;
            q = pv;
            if (startBlank) while (BlankLine(q)) { pv = PrevLineStart(q); if (pv < 0) return 0; q = pv; }
            while (!BlankLine(q)) { pv = PrevLineStart(q); if (pv < 0) return 0; q = pv; }
            return q;
        }

        // ---- Text objects ------------------------------------------------------------------

        bool TextObject(bool around, string obj, out Range r)
        {
            r = new Range();
            switch (obj)
            {
                case "w": return WordObject(around, false, out r);
                case "W": return WordObject(around, true, out r);
                case "\"": case "'": case "`": return QuoteObject(obj[0], around, out r);
                case "(": case ")": case "b": return BracketObject('(', ')', around, out r);
                case "{": case "}": case "B": return BracketObject('{', '}', around, out r);
                case "[": case "]": return BracketObject('[', ']', around, out r);
                case "<": case ">": return BracketObject('<', '>', around, out r);
                case "p": return ParagraphObject(around, out r);
            }
            return false;
        }

        int ObjCls(int p, bool big)
        {
            char c = Text[p];
            if (c == '\r' || c == '\n') return -1;
            return Cls(p, big);
        }

        bool WordObject(bool around, bool big, out Range r)
        {
            r = new Range();
            if (Text.Length == 0) return false;
            int p = Math.Min(Cursor, Text.Length - 1);
            int c = ObjCls(p, big);
            if (c < 0) return false;
            int s = p, e = p + 1;
            while (s > 0 && ObjCls(s - 1, big) == c) s--;
            while (e < Text.Length && ObjCls(e, big) == c) e++;
            if (around)
            {
                if (c != 0 && e < Text.Length && ObjCls(e, big) == 0)
                    while (e < Text.Length && ObjCls(e, big) == 0) e++;
                else if (c != 0)
                    while (s > LineStart(s) && ObjCls(s - 1, big) == 0) s--;
                else
                {
                    int c2 = e < Text.Length ? ObjCls(e, big) : -1;
                    if (c2 > 0) while (e < Text.Length && ObjCls(e, big) == c2) e++;
                }
            }
            r = new Range(s, e, false);
            return true;
        }

        bool QuoteObject(char q, bool around, out Range r)
        {
            r = new Range();
            int ls = LineStart(Cursor), ce = ContentEnd(Cursor);
            var quotes = new List<int>();
            for (int x = ls; x < ce; x++)
                if (Text[x] == q && (x == ls || Text[x - 1] != '\\')) quotes.Add(x);
            for (int k = 0; k + 1 < quotes.Count; k += 2)
            {
                int o = quotes[k], c = quotes[k + 1];
                if (Cursor <= c) // inside this pair, or before it (then Vim uses the next pair too)
                {
                    if (!around) { r = new Range(o + 1, c, false); return true; }
                    int s = o, e = c + 1;
                    if (e < ce && (Text[e] == ' ' || Text[e] == '\t')) { while (e < ce && (Text[e] == ' ' || Text[e] == '\t')) e++; }
                    else while (s > ls && (Text[s - 1] == ' ' || Text[s - 1] == '\t')) s--;
                    r = new Range(s, e, false);
                    return true;
                }
            }
            return false;
        }

        bool BracketObject(char open, char close, bool around, out Range r)
        {
            r = new Range();
            if (Text.Length == 0) return false;
            int p = Math.Min(Cursor, Text.Length - 1);
            int o = -1, depth = 0;
            if (Text[p] == open) o = p;
            else
            {
                for (int q = p; q >= 0; q--)
                {
                    char c = Text[q];
                    if (c == close && q != p) depth++;
                    else if (c == open)
                    {
                        if (depth == 0) { o = q; break; }
                        depth--;
                    }
                }
            }
            if (o < 0) return false;
            int cl = -1;
            depth = 0;
            for (int q = o + 1; q < Text.Length; q++)
            {
                char c = Text[q];
                if (c == open) depth++;
                else if (c == close)
                {
                    if (depth == 0) { cl = q; break; }
                    depth--;
                }
            }
            if (cl < 0) return false;
            r = around ? new Range(o, cl + 1, false) : new Range(o + 1, cl, false);
            return true;
        }

        bool ParagraphObject(bool around, out Range r)
        {
            int ls = LineStart(Cursor);
            bool blank = BlankLine(ls);
            int first = ls, last = ls;
            int pv;
            while ((pv = PrevLineStart(first)) >= 0 && BlankLine(pv) == blank) first = pv;
            int nx;
            while ((nx = NextLineStart(last)) >= 0 && BlankLine(nx) == blank) last = nx;
            if (around)
            {
                int extended = last;
                while ((nx = NextLineStart(extended)) >= 0 && BlankLine(nx) != blank) extended = nx;
                if (extended != last) last = extended;
                else while ((pv = PrevLineStart(first)) >= 0 && BlankLine(pv) != blank) first = pv;
            }
            r = LinesRange(first, last);
            return true;
        }

        // ---- Editing commands ------------------------------------------------------------

        void Put(bool after, int n)
        {
            string reg;
            bool lw;
            GetRegister(out reg, out lw);
            if (reg.Length == 0) return;
            if (lw)
            {
                var lines = new List<string>();
                for (int c = 0; c < n; c++) lines.Add(reg);
                string block = string.Join(NL, lines.ToArray());
                if (after)
                {
                    int next = NextLineStart(Cursor);
                    if (next < 0)
                    {
                        int at = Text.Length;
                        Insert(at, NL + block);
                        Cursor = FirstNonBlank(at + NL.Length);
                    }
                    else
                    {
                        Insert(next, block + NL);
                        Cursor = FirstNonBlank(next);
                    }
                }
                else
                {
                    int at = LineStart(Cursor);
                    Insert(at, block + NL);
                    Cursor = FirstNonBlank(at);
                }
            }
            else
            {
                var sb = new StringBuilder();
                for (int c = 0; c < n; c++) sb.Append(reg);
                string s = sb.ToString();
                int at = (after && ContentEnd(Cursor) > LineStart(Cursor)) ? Math.Min(Cursor + 1, Text.Length) : Cursor;
                Insert(at, s);
                Cursor = at + s.Length - 1;
            }
            ClampNormal();
        }

        void Join(int lines)
        {
            for (int c = 1; c < lines; c++)
            {
                int ce = ContentEnd(Cursor);
                int next = NextLineStart(Cursor);
                if (next < 0) break;
                int nb = next;
                int nce = ContentEnd(next);
                while (nb < nce && (Text[nb] == ' ' || Text[nb] == '\t')) nb++;
                bool needSpace = nb < nce && Text[nb] != ')' && ce > LineStart(Cursor) && Text[ce - 1] != ' ' && Text[ce - 1] != '\t';
                Text = Text.Remove(ce, nb - ce).Insert(ce, needSpace ? " " : "");
                Cursor = ce;
            }
            ClampNormal();
        }

        void ToggleCase(int n)
        {
            int ce = ContentEnd(Cursor);
            if (Cursor >= ce) return;
            int end = Math.Min(ce, Cursor + n);
            var sb = new StringBuilder(Text);
            for (int p = Cursor; p < end; p++)
                sb[p] = char.IsUpper(sb[p]) ? char.ToLower(sb[p]) : char.ToUpper(sb[p]);
            Text = sb.ToString();
            Cursor = end;
            ClampNormal();
        }

        bool Replace(string with, int n)
        {
            if (with.Length != 1) return false;
            int ce = ContentEnd(Cursor);
            if (Cursor + n > ce) return false;
            Text = Text.Remove(Cursor, n).Insert(Cursor, new string(with[0], n));
            Cursor += n - 1;
            return true;
        }

        bool UndoStep(bool redo)
        {
            Snap s;
            bool ok = redo ? history.Redo(Text, Cursor, out s) : history.Undo(Text, Cursor, out s);
            if (!ok) { Message = redo ? "already at newest change" : "already at oldest change"; return false; }
            Text = s.Text;
            Cursor = s.Caret;
            ClampNormal();
            return true;
        }

        void Repeat(int count)
        {
            if (lastChange == null) return;
            var keys = new List<string>(lastChange);
            if (count > 0)
            {
                int i = 0;
                ReadCount(keys, ref i);
                keys.RemoveRange(0, i);
                keys.InsertRange(0, SplitDigits(count));
            }
            replaying = true;
            pending.Clear();
            try
            {
                foreach (string k in keys)
                {
                    pending.Add(k);
                    if (RunNormal() != Parse.Incomplete) pending.Clear();
                }
            }
            finally { replaying = false; pending.Clear(); }
            if (count > 0) lastChange = keys;
        }

        static IEnumerable<string> SplitDigits(int n)
        {
            foreach (char c in n.ToString()) yield return c.ToString();
        }

        // ---- Search --------------------------------------------------------------------

        void StartSearch(bool forward)
        {
            searchReturn = Mode;
            searchForward = forward;
            searchBuf = "";
            Mode = VimMode.Search;
        }

        void SearchKey(string k)
        {
            switch (k)
            {
                case "<Esc>": Mode = searchReturn; return;
                case "<BS>":
                    if (searchBuf.Length == 0) { Mode = searchReturn; return; }
                    searchBuf = searchBuf.Substring(0, searchBuf.Length - 1);
                    return;
                case "<CR>":
                {
                    Mode = searchReturn;
                    if (searchBuf.Length > 0) lastSearch = searchBuf;
                    if (lastSearch == null) return;
                    lastSearchForward = searchForward;
                    int t = SearchFrom(lastSearch, Cursor, searchForward);
                    if (t >= 0) { Cursor = t; wantCol = -1; if (Mode == VimMode.Normal) ClampNormal(); }
                    return;
                }
            }
            if (k.Length == 1) searchBuf += k;
        }

        /// Plain-text search with smartcase, wrapping around the end.
        int SearchFrom(string pattern, int from, bool forward)
        {
            if (string.IsNullOrEmpty(pattern) || Text.Length == 0) return -1;
            StringComparison cmp = pattern.ToLowerInvariant() == pattern ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            int len = Text.Length, m = pattern.Length;
            if (forward)
            {
                int i = from + 1 <= len ? Text.IndexOf(pattern, Math.Min(from + 1, len), cmp) : -1;
                if (i >= 0) return i;
                i = Text.IndexOf(pattern, 0, cmp);
                if (i >= 0) Message = "search hit BOTTOM, continuing at TOP";
                else Message = "not found: " + pattern;
                return i;
            }
            for (int p = Math.Min(from - 1, len - m); p >= 0; p--)
                if (string.Compare(Text, p, pattern, 0, m, cmp) == 0) return p;
            for (int p = len - m; p >= from && p >= 0; p--)
                if (string.Compare(Text, p, pattern, 0, m, cmp) == 0) { Message = "search hit TOP, continuing at BOTTOM"; return p; }
            Message = "not found: " + pattern;
            return -1;
        }

        bool WordAt(int p, out int s, out int e)
        {
            s = e = p;
            int ce = ContentEnd(p);
            while (p < ce && Cls(p, false) != 2) p++;
            if (p >= ce) return false;
            s = p;
            while (s > LineStart(p) && Cls(s - 1, false) == 2) s--;
            e = p;
            while (e < ce && Cls(e, false) == 2) e++;
            return true;
        }

        // ---- Registers ------------------------------------------------------------------

        static string Normalize(string s)
        {
            return s.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", NL);
        }

        void SetRegister(string piece, bool linewise)
        {
            if (linewise && piece.EndsWith(NL)) piece = piece.Substring(0, piece.Length - NL.Length);
            else if (linewise && piece.EndsWith("\n")) piece = piece.Substring(0, piece.Length - 1);
            register = piece;
            registerLinewise = linewise;
            string clip = linewise ? piece + NL : piece;
            lastClipboardSet = clip;
            if (SetClipboard != null && clip.Length > 0) SetClipboard(clip);
        }

        void GetRegister(out string text, out bool linewise)
        {
            string clip = GetClipboard != null ? GetClipboard() : null;
            if (clip != null && clip.Length > 0 && Normalize(clip) != lastClipboardSet)
            {
                // Something else was copied since: paste that. Text ending in a newline pastes as lines.
                clip = Normalize(clip);
                linewise = clip.EndsWith(NL);
                text = linewise ? clip.Substring(0, clip.Length - NL.Length) : clip;
                return;
            }
            text = register;
            linewise = registerLinewise;
        }

        // ---- Helpers -------------------------------------------------------------------

        void Commit() { history.Checkpoint(Text, Cursor); }

        void Insert(int at, string s) { Text = Text.Insert(at, s); }

        static int ReadCount(List<string> t, ref int i)
        {
            int n = 0;
            while (i < t.Count && t[i].Length == 1 && char.IsDigit(t[i][0]) && !(n == 0 && t[i] == "0"))
            {
                n = Math.Min(n * 10 + (t[i][0] - '0'), 100000);
                i++;
            }
            return n;
        }

        int LineStart(int p)
        {
            if (p <= 0) return 0;
            int nl = Text.LastIndexOf('\n', Math.Min(p, Text.Length) - 1);
            return nl + 1;
        }

        /// Index just past the line's last character (where its "\r\n" starts, or the end of text).
        int ContentEnd(int p)
        {
            int ls = LineStart(p);
            int nl = ls < Text.Length ? Text.IndexOf('\n', ls) : -1;
            if (nl < 0) return Text.Length;
            if (nl > ls && Text[nl - 1] == '\r') nl--;
            return nl;
        }

        int NextLineStart(int p)
        {
            int ls = LineStart(p);
            int nl = ls < Text.Length ? Text.IndexOf('\n', ls) : -1;
            return nl < 0 ? -1 : nl + 1;
        }

        int PrevLineStart(int p)
        {
            int ls = LineStart(p);
            return ls == 0 ? -1 : LineStart(ls - 1);
        }

        int NewlineLengthBefore(int p)
        {
            if (p <= 0 || p > Text.Length || Text[p - 1] != '\n') return 0;
            return (p >= 2 && Text[p - 2] == '\r') ? 2 : 1;
        }

        int FirstNonBlank(int ls)
        {
            int ce = ContentEnd(ls), p = ls;
            while (p < ce && (Text[p] == ' ' || Text[p] == '\t')) p++;
            if (p == ce && ce > ls) p = ce - 1;
            return p;
        }

        string Indent(int p)
        {
            int ls = LineStart(p), ce = ContentEnd(p), q = ls;
            while (q < ce && (Text[q] == ' ' || Text[q] == '\t')) q++;
            return Text.Substring(ls, q - ls);
        }

        int LineAt(int line)
        {
            int p = 0;
            for (int i = 0; i < line; i++)
            {
                int next = NextLineStart(p);
                if (next < 0) break;
                p = next;
            }
            return p;
        }

        int CountNewlines(int a, int b)
        {
            int n = 0;
            for (int p = a; p < b && p < Text.Length; p++) if (Text[p] == '\n') n++;
            return n;
        }

        void ClampNormal()
        {
            if (Cursor > Text.Length) Cursor = Text.Length;
            if (Cursor < 0) Cursor = 0;
            int ls = LineStart(Cursor), ce = ContentEnd(Cursor);
            Cursor = ce > ls ? Math.Max(ls, Math.Min(Cursor, ce - 1)) : ls;
        }
    }
}
