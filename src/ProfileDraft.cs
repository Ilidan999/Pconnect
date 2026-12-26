using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Pconnect;

// Editing a row and selecting the profile for the next connection are separate actions.
// Keep the default by reference so renames, including temporary duplicates, cannot move it.
sealed class ProfileDraft
{
    readonly string original;
    public AppConfig Config { get; private set; }
    public List<Profile> Profiles => Config.profiles;
    public Profile Default { get; private set; }
    public bool CanAdd => Profiles.Count < 100;
    public bool Changed => JsonSerializer.Serialize(Config) != original;

    public ProfileDraft(AppConfig source)
    {
        original = JsonSerializer.Serialize(source);
        Config = JsonSerializer.Deserialize<AppConfig>(original);
        Default = Config.SelectedProfile;
    }

    public void Import(string json)
    {
        Config = ConfigStore.ReadPortableProfiles(json, Config.updateRepo);
        Default = Config.SelectedProfile;
    }

    public void MakeDefault(Profile profile)
    {
        if (profile == null || !Profiles.Contains(profile)) throw new ArgumentException(nameof(profile));
        Default = profile;
        Config.defaultProfile = profile.name;
    }

    public void Rename(Profile profile, string value)
    {
        profile.name = value.Trim();
        if (profile == Default) Config.defaultProfile = profile.name;
    }

    public Profile Add(string label, Profile copy = null)
    {
        if (!CanAdd) throw new InvalidOperationException();
        var profile = copy == null ? new Profile() : JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(copy));
        string suffix = copy == null ? "" : " — " + label;
        string stem = copy == null ? label : copy.name;
        for (int i = 1; ; i++)
        {
            var tail = suffix + (i == 1 ? "" : " " + i);
            int length = Math.Min(80 - tail.Length, stem.Length);
            if (length > 0 && char.IsHighSurrogate(stem[length - 1])) length--;
            var name = (stem[..length].TrimEnd() + tail).Trim();
            if (Profiles.Any(p => string.Equals(p.name, name, StringComparison.OrdinalIgnoreCase))) continue;
            profile.name = name;
            break;
        }
        Profiles.Add(profile);
        if (Default == null) MakeDefault(profile);
        return profile;
    }

    public Profile Remove(Profile profile)
    {
        int index = Profiles.IndexOf(profile);
        if (Profiles.Count < 2 || index < 0) return Default;
        Profiles.RemoveAt(index);
        var next = Profiles[Math.Min(index, Profiles.Count - 1)];
        if (profile == Default) MakeDefault(next);
        return next;
    }

    public Profile InvalidName()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return Profiles.FirstOrDefault(p => string.IsNullOrWhiteSpace(p.name) || p.name.Length > 80 ||
            p.name.Any(char.IsControl) || !seen.Add(p.name.Trim()));
    }
}
