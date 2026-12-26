using Pconnect;
using System.Text.Json;

static class ProfileChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var source = new AppConfig
        {
            defaultProfile = "Home", updateRepo = "local/project",
            profiles = [
                new Profile { name = "Office", adapter = "tun-A" },
                new Profile
                {
                    name = "Home", connect = "happ://connect", disconnect = "happ://disconnect",
                    adapter = "happ-xray", fixRouting = true, useDefaultKeywords = true,
                    interferingKeywords = ["keyword"], interferingServices = ["service"], interferingProcesses = ["client"]
                }
            ]
        };
        var original = JsonSerializer.Serialize(source);
        var draft = new ProfileDraft(source);
        var home = draft.Profiles[1];
        var office = draft.Profiles[0];
        check(!draft.Changed && home == draft.Default && home != source.SelectedProfile,
            "The draft preserves the default without sharing live profiles");
        draft.Rename(office, "  Office 1  ");
        check(draft.Changed && draft.Config.SelectedProfile == home && office.name == "Office 1",
            "Editing another profile never changes the default");
        draft.Rename(office, "hOmE");
        check(draft.InvalidName() == home && draft.Default == home, "Case-only duplicate cannot replace the default");
        draft.Rename(home, "Apartment");
        check(draft.Config.defaultProfile == "Apartment" && draft.Config.SelectedProfile == home && draft.InvalidName() == null,
            "Default follows the same object across renames");
        var copy = draft.Add("copy", home);
        var again = draft.Add("copy", home);
        check(copy.name == "Apartment — copy" && again.name == "Apartment — copy 2" &&
              copy.connect == home.connect && copy.fixRouting && copy.useDefaultKeywords && draft.Default == home,
            "Duplication preserves profile settings with unique names");
        copy.interferingServices.Clear();
        copy.interferingProcesses.Clear();
        copy.interferingKeywords.Add("two");
        check(home.interferingServices.Count == 1 && home.interferingProcesses.Count == 1 &&
              home.interferingKeywords.Count == 1, "The duplicate has independent lists");
        draft.MakeDefault(copy);
        var next = draft.Remove(copy);
        check(draft.Default == next && draft.Config.SelectedProfile == next, "Deleting the default chooses an existing neighbor");
        draft.Rename(again, " ");
        check(draft.InvalidName() == again, "Blank names are rejected");
        draft.Rename(again, "line\nbreak");
        check(draft.InvalidName() == again, "Control characters are rejected");
        draft.Rename(again, new string('A', 81));
        check(draft.InvalidName() == again, "Names over 80 characters are rejected");
        draft.Rename(again, new string('A', 72) + "🔒 VPN");
        var longName = draft.Add("copy", again);
        check(longName.name.Length <= 80 && !longName.name.Contains('�') &&
              JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(longName)).name == longName.name,
            "Long duplicate names keep valid Unicode");

        var before = JsonSerializer.Serialize(draft.Config);
        try { draft.Import("""{"profiles":[{"name":"a"},{"name":"A"}]}"""); throw new Exception("Invalid import accepted"); }
        catch (InvalidDataException) { }
        check(before == JsonSerializer.Serialize(draft.Config), "Invalid import does not destroy draft edits");
        draft.Import("""
            {"updateRepo":"untrusted/project","defaultProfile":"Other",
             "profiles":[{"name":"Home","connect":"happ://connect","disconnect":"happ://disconnect"},
                         {"name":"Other","adapter":"tun-B","connect":"arbitrary","clientPath":"file.exe",
                          "fixRouting":true,"interferingServices":["any"]}]}
            """);
        check(draft.Default.name == "Other" && draft.Config.updateRepo == "local/project" &&
              draft.Profiles[0].connect == "happ://connect" && draft.Default.connect == "" && draft.Default.clientPath == "" &&
              !draft.Default.fixRouting && draft.Default.interferingServices.Count == 0,
            "Import keeps the local feed and strips non-portable commands and actions");
        check(original == JsonSerializer.Serialize(source), "Cancelling all edits and imports leaves the original intact");

        var empty = new ProfileDraft(new AppConfig());
        var first = empty.Add("Profile");
        empty.Remove(first);
        check(empty.Default == first && empty.Profiles.Count == 1, "The first profile is the default and cannot be deleted");
        for (int i = 1; i < 100; i++) empty.Add("Profile");
        check(!empty.CanAdd && empty.InvalidName() == null && empty.Profiles.Last().name == "Profile 100",
            "Creation follows the same count limit as import");
    }
}
