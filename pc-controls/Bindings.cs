using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VictoryInput
{
    internal enum GameAction
    {
        MoveForward, MoveBack, MoveLeft, MoveRight, Sprint, Jump, Crouch, Interact,
        WeaponWheel, Map, DpadUp, DpadDown, DpadLeft, DpadRight, Fire, Aim,
        ActionX, ActionRB, LookBehind, Pause, Confirm, Back, PreviousTab,
        CameraUp, CameraDown, CameraLeft, CameraRight, AltFire, AltAim, AltInteract
    }

    public sealed class BindingProfile
    {
        public static readonly string[] Actions = Enum.GetNames(typeof(GameAction));
        static readonly string[] defaultTokens = {
            "W","S","A","D","Shift","Space","Ctrl","F","Tab","M","Up","Down","Left","Right",
            "MouseLeft","MouseRight","X","E","H","Escape","Enter","Backspace","Q",
            "I","K","J","L","C","Z","Y"
        };
        static readonly Dictionary<string,int> keyCodes = BuildKeyCodes();
        public static readonly string[] Tokens = new List<string>(keyCodes.Keys).ToArray();
        readonly string[] bindings = new string[Actions.Length];

        BindingProfile() { }

        static Dictionary<string,int> BuildKeyCodes()
        {
            var codes = new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            codes.Add("None", 0);
            for (char c = 'A'; c <= 'Z'; c++) codes.Add(c.ToString(), c);
            for (char c = '0'; c <= '9'; c++) codes.Add(c.ToString(), c);
            codes.Add("MouseLeft", 1); codes.Add("MouseRight", 2); codes.Add("MouseMiddle", 4);
            codes.Add("MouseX1", 5); codes.Add("MouseX2", 6);
            codes.Add("Backspace", 8); codes.Add("Tab", 9); codes.Add("Enter", 13);
            codes.Add("Shift", 16); codes.Add("Ctrl", 17); codes.Add("Escape", 27);
            codes.Add("Space", 32); codes.Add("Left", 37); codes.Add("Up", 38);
            codes.Add("Right", 39); codes.Add("Down", 40);
            return codes;
        }

        public static BindingProfile Defaults()
        {
            var profile = new BindingProfile();
            defaultTokens.CopyTo(profile.bindings, 0);
            return profile;
        }

        static int Find(string[] names, string value)
        {
            return Array.FindIndex(names, delegate(string name) {
                return String.Equals(value, name, StringComparison.OrdinalIgnoreCase);
            });
        }

        static int ActionIndex(string action)
        {
            int index = Find(Actions, action);
            if (index < 0) throw new FormatException("Ação desconhecida: " + action);
            return index;
        }

        public string Get(string action) { return bindings[ActionIndex(action)]; }
        internal int KeyCode(GameAction action) { return keyCodes[bindings[(int)action]]; }

        public void Set(string action, string token)
        {
            int index = ActionIndex(action);
            int key = Find(Tokens, token);
            if (key < 0) throw new FormatException("Tecla ou botão desconhecido: " + token);
            int other = Find(bindings, Tokens[key]);
            if (keyCodes[Tokens[key]] != 0 && other >= 0 && index != other)
                throw new FormatException("A tecla " + Tokens[key] + " já está atribuída a " + Actions[other] + ".");
            bindings[index] = Tokens[key];
        }

        public static BindingProfile Parse(string text)
        {
            if (text == null || text.Length > 16384) throw new FormatException("Tamanho de configuração inválido.");
            var profile = new BindingProfile();
            bool section = false;
            using (var reader = new StringReader(text.TrimStart('\uFEFF')))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                    if (line.Equals("[Bindings]", StringComparison.OrdinalIgnoreCase) && !section)
                    {
                        section = true;
                        continue;
                    }
                    int equal = line.IndexOf('=');
                    if (!section || equal < 1) throw new FormatException("Linha inválida em bindings.ini: " + line);
                    string action = line.Substring(0, equal).Trim();
                    if (profile.Get(action) != null) throw new FormatException("Ação repetida: " + action);
                    profile.Set(action, line.Substring(equal + 1).Trim());
                }
            }
            for (int i = 0; i < Actions.Length; i++)
                if (profile.bindings[i] == null) throw new FormatException("Falta a ação " + Actions[i] + ".");
            return profile;
        }

        public string Serialize()
        {
            var rows = new StringBuilder().AppendLine("[Bindings]");
            for (int i = 0; i < Actions.Length; i++)
                rows.Append(Actions[i]).Append('=').AppendLine(bindings[i]);
            return rows.ToString();
        }
    }
}
