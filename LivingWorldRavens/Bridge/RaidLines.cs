using System;
using System.Collections.Generic;

namespace LwcRavens;

public static class RaidLines
{
    private sealed class Raid
    {
        public Raid(string title, string icon, string pause, string resume)
            => (Title, Icon, Pause, Resume) = (title, icon, pause, resume);

        public string Title { get; }
        public string Icon { get; }
        public string Pause { get; }
        public string Resume { get; }
    }
    private static readonly Dictionary<string, Raid> Raids = new(StringComparer.OrdinalIgnoreCase)
    {
        ["army_eikthyr"] = new("Eikthyr’s rally", "🐗", "Something snorted from the hedge. It can wait there a little longer.", "The boars have found their nerve. The Necks are still trying to catch it."),
        ["army_theelder"] = new("The moving forest", "🌲", "The stones have stopped flying. There’s still a shaman in all that green.", "A brute has stepped out between the trees. I see the shaman keeping behind it."),
        ["army_bonemass"] = new("The swamp’s dead", "🛡️", "No Draugr on the bank for the moment. I can hear the reeds rubbing together.", "Back come the Draugr. The bones behind them are making an awful lot of noise for people who don’t breathe."),
        ["foresttrolls"] = new("The trolls", "🪨", "Hugin says the ground has stopped shaking. I’m waiting for the hanging cups to agree.", "The cups are rattling again. There’s your second opinion, Hugin."),
        ["wolves"] = new("The wolf hunt", "🐺", "There’s a gap in the howling. Listen for the things that don’t howl.", "One voice on the ridge, paws on either side. The pack has taken up the hunt."),
        ["skeletons"] = new("The skeleton surprise", "🦴", "The ribs have stopped rattling. It’s a rare chance to hear something with lungs.", "The bones have started their percussion again. The conductor smells dreadful."),
        ["army_moder"] = new("The drakes", "❄️", "The drakes broke off their passes. I’d let the roof have this moment.", "The shingles have gone white in a fresh stripe. The drakes are making another pass."),
        ["blobs"] = new("The oozers", "🫧", "The bouncing stopped. The smell has declined to follow suit.", "That wobble behind the fence has friends. The Oozers are back."),
        ["surtlings"] = new("The Surtlings", "🔥", "The sparks have dropped out of sight. Keep the wet ground close.", "Those little fires are running up the bank again. I liked them better in the hearth."),
        ["ghosts"] = new("The ghosts and Wraiths", "👻", "The Wraiths have gone quiet. That is, admittedly, their usual manner.", "The cold has come back through my feathers. The Wraiths were just out of sight."),
        ["bats"] = new("The bats", "🦇", "A pause in the flapping. This is the hens’ chance to state their grievances.", "The eaves are squeaking again. Hugin, kindly stop telling the bats they’re honorary birds."),
        ["army_goblin"] = new("The Fuling horde", "🛡️", "There’s a gap between laughs. The shaman has plenty of breath left.", "The small ones have started laughing again. Here comes the one with the very large club."),
        ["army_gjall"] = new("The Gjall", "🔥", "The Gjall’s call has dropped away. Take a moment to check your backs for Ticks.", "Hear that long note? Take cover before the fog drops anything else on us."),
        ["army_seekers"] = new("The Seekers", "🪲", "The mist has stopped buzzing. I’m listening for the small legs now.", "The Seekers are back above the rocks. Watch where the Broods are coming through."),
        ["hildirboss1"] = new("Brenna’s raid", "🔥", "Brenna’s glow has fallen back. There’s still a little bone music down there.", "Up comes Brenna’s fire again. The rattling means she hasn’t come alone."),
        ["hildirboss2"] = new("Geirrhafa’s raid", "❄️", "The howls have moved up the slope. Keep an eye on the lower path for Cultists.", "Geirrhafa’s coming down again. The howls are only one part of the news."),
        ["hildirboss3"] = new("Zil and Thungr’s raid", "🛡️", "We’ve a break from the brothers. Their audience has finally stopped laughing.", "Zil and Thungr are making another entrance. The Fulings know when to laugh this time."),
        ["army_charred"] = new("The Charred army", "🏹", "The arrows have let up. I can see the ash stirring behind the Warriors.", "The Warriors have picked up their march. Get down before the marksmen catch up."),
        ["army_charredspawners"] = new("The summoned dead", "☠️", "The piles have stopped assembling themselves. Hugin wants to count the ribs. I’m staying here.", "The ash is throwing up Twitchers again. I’ve entirely lost count of the spare parts."),
        ["army_elakingar"] = new("The Eyeless Ones", "❄️", "The scraping under the frost has gone quiet. I’m keeping my feet off it.", "They’re breaking up through the frost again. The Eyeless Ones know precisely where our feet are."),
        ["army_jotuns"] = new("The Jotun raid", "❄️", "There’s a pause between those great steps. I can finally hear the snow landing.", "The Krigen are back on the ridge. The Elakings have found the shorter way down."),
    };

    public static string Title(string id) => Raids.TryGetValue(id, out var raid)
        ? raid.Title
        : string.IsNullOrWhiteSpace(id) ? "" : "An unnamed raid";

    public static string Icon(string id) => Raids.TryGetValue(id, out var raid) ? raid.Icon : "🛡️";

    public static void Revise(string __1, string __3, ref string __result)
    {
        if (!Raids.TryGetValue(__1, out var raid) || string.IsNullOrEmpty(__result)) return;
        bool pause = __3 == "pause" && __result.StartsWith("Quiet for a spell.", StringComparison.Ordinal);
        bool resume = __3 == "resume" && __result.StartsWith("The quiet is spent.", StringComparison.Ordinal);
        if (!pause && !resume) return;
        int gap = __result.IndexOf("\n\n", StringComparison.Ordinal);
        string prefix = gap < 0
            ? pause ? "**Raid paused.**" : "**Raid resumed.**"
            : __result.Substring(gap + 2);
        __result = prefix + "\n\n" + raid.Icon + " " + (pause ? raid.Pause : raid.Resume);
    }
}
