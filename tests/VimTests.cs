// Tests for the Vim engine. Run with tests\run-tests.ps1 (no SDK needed).
// Each case: starting text with | for the cursor, keys typed, expected text with | for the cursor.
using System;
using System.Collections.Generic;
using Napkin;

static class VimTests
{
    static int failed;

    static int Main()
    {
        Run("hello |world", "x", "hello |orld");
        Run("|one two three", "dw", "|two three");
        Run("one |two three", "cwX<Esc>", "one |X three");
        Run("|a\nb\nc", "dd", "|b\nc");
        Run("a\nb\n|c", "dd", "a\n|b");
        Run("|a\nb\nc", "yyp", "a\n|a\nb\nc");
        Run("|a\nb\nc", "2dd", "|c");
        Run("foo(|bar baz)", "di(", "foo(|)");
        Run("say \"hel|lo there\" now", "ci\"x<Esc>", "say \"|x\" now");
        Run("|abc", "~~", "AB|c");
        Run("|one two", "w", "one |two");
        Run("|one two", "e", "on|e two");
        Run("one two |three", "b", "one |two three");
        Run("|foo bar", "$", "foo ba|r");
        Run("  foo b|ar", "^", "  |foo bar");
        Run("  foo b|ar", "0", "|  foo bar");
        Run("|line1\nline2", "J", "line1| line2");
        Run("|abc", "Ad<Esc>", "abc|d");
        Run("|a\nb", "ox<Esc>", "a\n|x\nb");
        Run("|a\nb", "Ox<Esc>", "|x\na\nb");
        Run("|hello", "xu", "|hello");
        Run("|aaa", "x.", "|a");
        Run("|foo foo", "cwbar<Esc>w.", "bar ba|r");
        Run("|abc def abc", "/abc<CR>", "abc def |abc");
        Run("|abc def abc", "/abc<CR>n", "|abc def abc");
        Run("|abc def abc", "/def<CR>N", "abc |def abc");
        Run("|hello world", "vlld", "|lo world");
        Run("|a\nb\nc", "Vjd", "|c");
        Run("foo b|ar baz", "ciwX<Esc>", "foo |X baz");
        Run("foo b|ar baz", "daw", "foo |baz");
        Run("a\nb\n\n|c\nd", "dap", "a\n|b");
        Run("|a,b,c", "f,;", "a,b|,c");
        Run("|a,b,c", "dt,", "|,b,c");
        Run("a,b,|c", "F,", "a,b|,c");
        Run("|a b c d", "2w", "a b |c d");
        Run("|a b c d", "d2w", "|c d");
        Run("a |b\nc", "dw", "a| \nc");
        Run("|ab", "ylP", "|aab");
        Run("a\nb\n|c", "gg", "|a\nb\nc");
        Run("|a\nb\nc", "G", "a\nb\n|c");
        Run("a\n|b\nc", "dG", "|a");
        Run("|abc", "xu<C-r>", "|bc");
        Run("|abc", "rx", "|xbc");
        Run("|", "ihello<Esc>u", "|");
        Run("  |foo\nbar", "ccx<Esc>", "  |x\nbar");
        Run("|foo bar", "yiwwviwp", "foo fo|o");
        Run("|a\nb", "jyyp", "a\nb\n|b");
        Run("|foo bar foo", "*", "foo bar |foo");
        Run("|a\nb\n\nc", "}", "a\nb\n|\nc");
        Run("a\nb\n\n|c", "{", "a\nb\n|\nc");
        Run("|abc", "3x", "|");
        Run("|abcdef", "3l2x", "abc|f");
        Run("|one\ntwo\nthree", "jdk", "|three");
        Run("|ab\ncd", "lj", "ab\nc|d");
        Run("|long line\nx\nlong line", "$jj", "long line\nx\nlong lin|e");
        Run("|x(a(b)c)", "fbdi(", "x(a(|)c)");
        Run("|x(a(b)c)", "fbda(", "x(a|c)");
        Run("|x{\n  y\n}", "jdi{", "x{|}");
        Run("|a b", "wi<BS><Esc>", "|ab");
        Run("|one two", "dwu", "|one two");
        Run("|one two", "cwX<Esc>u", "|one two");
        Run("|a\nb\nc\nd", "Vjy", "|a\nb\nc\nd");
        Run("|a\nb\nc\nd", "VjyGp", "a\nb\nc\nd\n|a\nb");
        Run("|abc", "vy$p", "abc|a");
        Run("|abc", "D", "|");
        Run("ab|cdef", "C!<Esc>", "ab|!");
        Run("|hello", "5.", "|hello"); // nothing to repeat yet
        Run("|a1 a2 a3", "x2.", "|a2 a3");
        Run("|abc", "<Esc>x", "|bc");
        Run("|Hello", "v~", "|hello");
        Run("|ab", "vU", "|Ab");
        Run("|foo\nbar", "vjd", "|ar");
        Run("|a\n\nb", "w", "a\n|\nb");
        Run("a\n\n|b", "b", "a\n|\nb");
        Run("|foo.bar", "w", "foo|.bar");
        Run("|foo.bar baz", "W", "foo.bar |baz");
        Run("|x", "d<Esc>x", "|");
        Run("|abc", "/zzz<CR>", "|abc");

        // Undo history used outside Vim mode
        var h = new UndoHistory();
        h.Reset("", 0);
        h.Checkpoint("a", 1);
        h.Checkpoint("ab", 2);
        Snap s;
        Check(h.Undo("abc", 3, out s) && s.Text == "ab", "undo steps back one checkpoint");
        Check(h.Undo(s.Text, s.Caret, out s) && s.Text == "a", "undo steps back again");
        Check(h.Redo(s.Text, s.Caret, out s) && s.Text == "ab", "redo steps forward");
        h.Checkpoint("abX", 3);
        Check(!h.Redo("abX", 3, out s), "new edit clears redo");

        Console.WriteLine(failed == 0 ? "ALL PASS" : failed + " FAILED");
        return failed;
    }

    static void Check(bool ok, string what)
    {
        if (!ok) { failed++; Console.WriteLine("FAIL " + what); }
    }

    static void Run(string start, string keys, string expected)
    {
        string text = start.Replace("\n", "\r\n");
        int cursor = text.IndexOf('|');
        text = text.Remove(cursor, 1);
        var history = new UndoHistory();
        history.Reset(text, cursor); // the app does this when it loads the notes
        var e = new VimEngine(history);
        string clip = null;
        e.GetClipboard = () => clip;
        e.SetClipboard = v => clip = v;
        e.Load(text, cursor);
        foreach (string k in Tokens(keys)) e.Key(k);
        string got = (e.Text.Insert(Math.Min(e.Cursor, e.Text.Length), "|")).Replace("\r\n", "\n");
        bool ok = got == expected;
        if (!ok) failed++;
        Console.WriteLine((ok ? "pass " : "FAIL ") + Show(start) + "  " + keys + "  =>  " + Show(got) + (ok ? "" : "   (expected " + Show(expected) + ")"));
    }

    static string Show(string s) { return "\"" + s.Replace("\n", "\\n") + "\""; }

    static IEnumerable<string> Tokens(string keys)
    {
        for (int i = 0; i < keys.Length; i++)
        {
            if (keys[i] == '<')
            {
                int close = keys.IndexOf('>', i);
                if (close > i + 1) { yield return keys.Substring(i, close - i + 1); i = close; continue; }
            }
            yield return keys[i].ToString();
        }
    }
}
