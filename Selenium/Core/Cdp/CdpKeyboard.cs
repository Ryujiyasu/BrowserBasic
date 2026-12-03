// Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).

using System;

namespace Selenium.Core.Cdp {

    /// <summary>
    /// Types a JSON Wire key sequence (plain characters and the Keys.* code
    /// points U+E000..U+E03D) with Input.dispatchKeyEvent. Modifier keys stay
    /// down until Keys.Null or the end of the sequence, as with chromedriver.
    /// </summary>
    class CdpKeyboard {

        const int MOD_ALT = 1, MOD_CTRL = 2, MOD_META = 4, MOD_SHIFT = 8;

        // A US keyboard: each character of UNSHIFTED gives the one below it in
        // SHIFTED with Shift down.
        const string UNSHIFTED = "`1234567890-=[]\\;',./";
        const string SHIFTED   = "~!@#$%^&*()_+{}|:\"<>?";

        // The punctuation keys of a US keyboard, unshifted and shifted, with
        // their key codes.
        const string PUNCTUATION = "`-=[]\\;',./~_+{}|:\"<>?";
        static readonly int[] PUNCTUATION_VK = {
            192, 189, 187, 219, 221, 220, 186, 222, 188, 190, 191,
            192, 189, 187, 219, 221, 220, 186, 222, 188, 190, 191 };
        static readonly string[] PUNCTUATION_CODE = {
            "Backquote", "Minus", "Equal", "BracketLeft", "BracketRight", "Backslash",
            "Semicolon", "Quote", "Comma", "Period", "Slash",
            "Backquote", "Minus", "Equal", "BracketLeft", "BracketRight", "Backslash",
            "Semicolon", "Quote", "Comma", "Period", "Slash" };

        struct KeyDef {
            public string Key, Code, Text;
            public int VirtualKey, Location;
            public KeyDef(string key, string code, int vk, string text = null, int location = 0) {
                Key = key; Code = code; VirtualKey = vk; Text = text; Location = location;
            }
        }

        private readonly Func<string, Dictionary, Dictionary> _call;
        private int _modifiers;

        /// <param name="call">Sends a command to the page session.</param>
        public CdpKeyboard(Func<string, Dictionary, Dictionary> call) {
            _call = call;
        }

        /// <summary>Modifiers held down, as Input.dispatchMouseEvent wants them.</summary>
        public int Modifiers {
            get { return _modifiers; }
        }

        /// <summary>
        /// Types the sequence. An element's SendKeys releases the modifiers at
        /// the end; the session's keyboard (Keyboard.KeyDown, KeyUp, SendKeys)
        /// keeps them down until they are sent again, as chromedriver does.
        /// </summary>
        public void Type(string text, bool releaseModifiers = true) {
            foreach (char c in text) {
                if (c >= '' && c <= '') {
                    TypeSpecial(c);
                } else {
                    TypeChar(c);
                }
            }
            if (releaseModifiers)
                ReleaseModifiers();
        }

        private void TypeSpecial(char c) {
            switch (c) {
                case '': ReleaseModifiers(); return;
                case '': ToggleModifier(MOD_SHIFT, new KeyDef("Shift", "ShiftLeft", 16, null, 1)); return;
                case '': ToggleModifier(MOD_CTRL, new KeyDef("Control", "ControlLeft", 17, null, 1)); return;
                case '': ToggleModifier(MOD_ALT, new KeyDef("Alt", "AltLeft", 18, null, 1)); return;
                case '': ToggleModifier(MOD_META, new KeyDef("Meta", "MetaLeft", 91, null, 1)); return;
            }
            KeyDef? def = Special(c);
            if (def.HasValue)
                Press(def.Value);
        }

        private static KeyDef? Special(char c) {
            switch (c) {
                case '': return new KeyDef("Cancel", "Abort", 3);
                case '': return new KeyDef("Help", "Help", 6);
                case '': return new KeyDef("Backspace", "Backspace", 8);
                case '': return new KeyDef("Tab", "Tab", 9);
                case '': return new KeyDef("Clear", "NumpadEqual", 12);
                case '': return new KeyDef("Enter", "NumpadEnter", 13, "\r", 3);
                case '': return new KeyDef("Enter", "Enter", 13, "\r");
                case '': return new KeyDef("Pause", "Pause", 19);
                case '': return new KeyDef("Escape", "Escape", 27);
                case '': return new KeyDef(" ", "Space", 32, " ");
                case '': return new KeyDef("PageUp", "PageUp", 33);
                case '': return new KeyDef("PageDown", "PageDown", 34);
                case '': return new KeyDef("End", "End", 35);
                case '': return new KeyDef("Home", "Home", 36);
                case '': return new KeyDef("ArrowLeft", "ArrowLeft", 37);
                case '': return new KeyDef("ArrowUp", "ArrowUp", 38);
                case '': return new KeyDef("ArrowRight", "ArrowRight", 39);
                case '': return new KeyDef("ArrowDown", "ArrowDown", 40);
                case '': return new KeyDef("Insert", "Insert", 45);
                case '': return new KeyDef("Delete", "Delete", 46);
                case '': return new KeyDef(";", "Semicolon", 186, ";");
                case '': return new KeyDef("=", "Equal", 187, "=");
                case '': return new KeyDef("*", "NumpadMultiply", 106, "*", 3);
                case '': return new KeyDef("+", "NumpadAdd", 107, "+", 3);
                case '': return new KeyDef(",", "NumpadComma", 108, ",", 3);
                case '': return new KeyDef("-", "NumpadSubtract", 109, "-", 3);
                case '': return new KeyDef(".", "NumpadDecimal", 110, ".", 3);
                case '': return new KeyDef("/", "NumpadDivide", 111, "/", 3);
            }
            if (c >= '' && c <= '') {   // Numpad0..9
                int n = c - '';
                return new KeyDef(n.ToString(), "Numpad" + n, 96 + n, n.ToString(), 3);
            }
            if (c >= '' && c <= '') {   // F1..F12
                int n = c - '' + 1;
                return new KeyDef("F" + n, "F" + n, 111 + n);
            }
            return null;
        }

        private void TypeChar(char c) {
            string s = c.ToString();
            int vk = 0;
            string code = "";
            char u = char.ToUpperInvariant(c);
            if (u >= 'A' && u <= 'Z') { vk = u; code = "Key" + u; }
            else if (c >= '0' && c <= '9') { vk = c; code = "Digit" + c; }
            else if (c == ' ') { vk = 32; code = "Space"; }
            else if (c == '\n' || c == '\r') { Press(new KeyDef("Enter", "Enter", 13, "\r")); return; }
            else if (c == '\t') { Press(new KeyDef("Tab", "Tab", 9)); return; }
            else {
                int k = PUNCTUATION.IndexOf(c);
                if (k >= 0) { vk = PUNCTUATION_VK[k]; code = PUNCTUATION_CODE[k]; }
            }

            // With Shift down a key gives its upper character on a US keyboard,
            // as with chromedriver: Shift + "a1;/-" types "A!:?_" (2.0.9.0 with
            // chromedriver 2.21 and 158).
            if ((_modifiers & MOD_SHIFT) != 0 && c < 128) {
                if (vk >= 'A' && vk <= 'Z') {
                    s = u.ToString();
                } else {
                    int k = UNSHIFTED.IndexOf(c);
                    if (k >= 0) s = SHIFTED[k].ToString();
                }
            }

            // With Control, Alt or Meta down the key is a shortcut: no text.
            bool shortcut = (_modifiers & (MOD_CTRL | MOD_ALT | MOD_META)) != 0;
            Press(new KeyDef(s, code, vk, shortcut ? null : s));
        }

        private void Press(KeyDef def) {
            Dispatch(def.Text != null ? "keyDown" : "rawKeyDown", def);
            Dispatch("keyUp", def);
        }

        private void ToggleModifier(int flag, KeyDef def) {
            if ((_modifiers & flag) != 0) {
                _modifiers &= ~flag;
                Dispatch("keyUp", def);
            } else {
                _modifiers |= flag;
                Dispatch("rawKeyDown", def);
            }
        }

        private void ReleaseModifiers() {
            if ((_modifiers & MOD_SHIFT) != 0) ToggleModifier(MOD_SHIFT, new KeyDef("Shift", "ShiftLeft", 16, null, 1));
            if ((_modifiers & MOD_CTRL) != 0) ToggleModifier(MOD_CTRL, new KeyDef("Control", "ControlLeft", 17, null, 1));
            if ((_modifiers & MOD_ALT) != 0) ToggleModifier(MOD_ALT, new KeyDef("Alt", "AltLeft", 18, null, 1));
            if ((_modifiers & MOD_META) != 0) ToggleModifier(MOD_META, new KeyDef("Meta", "MetaLeft", 91, null, 1));
        }

        private void Dispatch(string type, KeyDef def) {
            var p = new Dictionary();
            p.Add("type", type);
            p.Add("modifiers", _modifiers);
            p.Add("key", def.Key);
            if (def.Code.Length != 0)
                p.Add("code", def.Code);
            if (def.VirtualKey != 0) {
                p.Add("windowsVirtualKeyCode", def.VirtualKey);
                p.Add("nativeVirtualKeyCode", def.VirtualKey);
            }
            if (def.Location != 0)
                p.Add("location", def.Location);
            if (type == "keyDown" && def.Text != null) {
                p.Add("text", def.Text);
                p.Add("unmodifiedText", def.Text);
            }
            _call("Input.dispatchKeyEvent", p);
        }

    }

}
