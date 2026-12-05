using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PhasOverlay
{
    /// <summary>The three settings only a custom difficulty can change. Map Size is per match, so it is not one.</summary>
    public sealed record CustomValues(int Evidence, int Hunt, int Speed)
    {
        public bool IsValid() => Evidence is >= 0 and <= 3 && Hunt is >= 0 and <= 2 && Speed is >= 0 and <= 4;
    }

    public sealed class SavedDifficulty
    {
        public string Name { get; set; } = "";
        public CustomValues Values { get; set; } = new(3, 1, 2);
    }

    /// <summary>The player's saved custom difficulties, the one in use, and plain Custom's own last settings.
    /// Selected only means something while the difficulty is Custom; presets and Weekly clear it.</summary>
    public sealed class CustomDifficulties
    {
        public const int MaxName = 24;
        public const int MaxSaved = 30;

        private static readonly string[] Reserved = { "Amateur", "Intermediate", "Professional", "Nightmare", "Insanity", "Weekly", "Custom" };

        private sealed class FileShape
        {
            public string? Selected { get; set; }
            public CustomValues? Last { get; set; }
            public List<SavedDifficulty?>? Saved { get; set; }
        }

        private readonly string _path;
        private readonly List<SavedDifficulty> _saved = new();
        private (SavedDifficulty? Entry, CustomValues Values)? _pending;
        private bool _inRoom;

        public CustomDifficulties(string path)
        {
            _path = path;
            Load();
        }

        public IReadOnlyList<SavedDifficulty> Saved => _saved;
        public SavedDifficulty? Selected { get; private set; }
        public CustomValues? Last { get; private set; }

        /// <summary>Whether these values are worth a Save: changed on a saved one, or not saved yet on plain Custom.</summary>
        public bool CanSave(bool onCustom, CustomValues current) =>
            onCustom && (Selected != null ? Selected.Values != current : _saved.Count < MaxSaved && _saved.All(s => s.Values != current));

        /// <summary>Custom is in use with these values, as an entry or (null) as plain Custom.</summary>
        public void Use(SavedDifficulty? entry, CustomValues values)
        {
            _pending = null;
            var selected = entry != null && _saved.Contains(entry) ? entry : null;
            var last = selected == null ? values : Last;
            if (selected == Selected && last == Last) return;
            Selected = selected;
            Last = last;
            Write();
        }

        /// <summary>A preset or the Weekly is in use.</summary>
        public void Leave()
        {
            _pending = null;
            if (Selected == null) return;
            Selected = null;
            Write();
        }

        /// <summary>First sight of plain Custom's settings, so leaving it cannot lose them.</summary>
        public void RememberIfUnknown(CustomValues current)
        {
            if (Last != null || Selected != null || !current.IsValid()) return;
            Last = current;
            Write();
        }

        /// <summary>Before a room's settings land. Only the first time in a room are the current ones still the player's own.</summary>
        public void EnterRoom(bool onCustom, CustomValues current)
        {
            if (!_inRoom && onCustom) RememberIfUnknown(current);
            _inRoom = true;
        }

        public void LeaveRoom() => _inRoom = false;

        /// <summary>The host asked the room for Custom; it only takes effect once the room answers.</summary>
        public void Ask(SavedDifficulty? entry, CustomValues values) => _pending = (entry, values);

        /// <summary>The room's settings arrived. A guest's own saved difficulties and Custom settings stay untouched.</summary>
        public void OnRoom(bool host, bool custom, CustomValues values)
        {
            if (!host) _pending = null;
            if (custom && _pending is { } asked && asked.Values == values)
            {
                Use(asked.Entry, values);
                return;
            }
            if ((!host || !custom) && Selected != null)
            {
                Selected = null;
                Write();
            }
        }

        private static string Clean(string? name) =>
            new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();

        private bool NameFree(string name, SavedDifficulty? except) =>
            name.Length is > 0 and <= MaxName
            && !Reserved.Contains(name, StringComparer.OrdinalIgnoreCase)
            && !_saved.Any(s => s != except && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Saves under a name and selects it. The selected one's own name updates it; any other saved name is refused.</summary>
        public bool TrySave(string name, CustomValues values)
        {
            name = Clean(name);
            if (!values.IsValid() || !NameFree(name, Selected)) return false;

            if (Selected != null && Selected.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                Selected.Name = name;
                Selected.Values = values;
            }
            else
            {
                if (_saved.Count >= MaxSaved) return false;
                var entry = new SavedDifficulty { Name = name, Values = values };
                _saved.Add(entry);
                Selected = entry;
            }
            Write();
            return true;
        }

        public bool TryRename(SavedDifficulty entry, string name)
        {
            name = Clean(name);
            if (!_saved.Contains(entry) || !NameFree(name, entry)) return false;
            entry.Name = name;
            Write();
            return true;
        }

        /// <summary>Deleting the one in use leaves its settings on plain Custom.</summary>
        public void Delete(SavedDifficulty entry, CustomValues current)
        {
            if (!_saved.Remove(entry)) return;
            if (_pending is { } asked && asked.Entry == entry) _pending = (null, asked.Values);
            if (Selected == entry)
            {
                Selected = null;
                Last = current;
            }
            Write();
        }

        /// <summary>After settings.txt is read: the selection only holds on Custom.</summary>
        public void Start(bool onCustom, CustomValues current)
        {
            if (!onCustom) Leave();
            else RememberIfUnknown(current);
        }

        private void Load()
        {
            if (!File.Exists(_path)) return;
            try
            {
                var file = JsonSerializer.Deserialize<FileShape>(File.ReadAllText(_path));
                if (file == null) return;
                foreach (var s in file.Saved ?? new())
                {
                    if (s?.Values == null || !s.Values.IsValid()) continue;
                    s.Name = Clean(s.Name);
                    if (_saved.Count < MaxSaved && NameFree(s.Name, null)) _saved.Add(s);
                }
                if (file.Last?.IsValid() == true) Last = file.Last;
                Selected = _saved.FirstOrDefault(s => s.Name.Equals(file.Selected, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex)
            {
                AppLog.Warn("Reading the saved difficulties failed", ex);
                try { File.Copy(_path, _path + ".bak", overwrite: true); } catch { }
            }
        }

        private void Write()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                string temp = _path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(
                    new FileShape { Selected = Selected?.Name, Last = Last, Saved = _saved.ToList<SavedDifficulty?>() },
                    new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temp, _path, overwrite: true);
            }
            catch (Exception ex) { AppLog.Warn("Saving the custom difficulties failed", ex); }
        }
    }
}
