namespace Holster;

/// <param name="Default">What the mod uses if its file doesn't have the key. Null if the mod writes all keys itself.</param>
sealed record KnownSetting(string Key, string Section, string Label, string Help, string? Default = null)
{
    public IReadOnlyList<Option>? Options { get; init; }
    public int? Min { get; init; }
    public int? Max { get; init; }
    public bool? ZeroToo { get; init; }
    public bool IsText { get; init; }
    public string? Since { get; init; }
}

/// <summary>Better words for the settings of mods many people have. Any other mod's settings work too, with the comments in its file.</summary>
static class KnownSettings
{
    public static readonly IReadOnlyDictionary<string, KnownSetting[]> All = new Dictionary<string, KnownSetting[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["cursed"] =
        [
            new("any_round", "Rounds", "Any round in any gun", "Turns on the four settings below it."),
            new("any_round_chamber", "Rounds", "In the chamber", "Needs “Any round in any gun”."),
            new("any_round_bolt", "Rounds", "Into the bolt and into clips", "Needs “Any round in any gun”."),
            new("any_round_magazine", "Rounds", "In magazines and feeders", "Needs “Any round in any gun”."),
            new("any_round_speedloader", "Rounds", "In speedloaders", "Needs “Any round in any gun”."),
            new("cycle_any_round", "Rounds", "Wrong rounds work the bolt", "The gun cycles as far and as fast as with its own rounds."),
            new("eject_any_length", "Rounds", "Eject rounds that are too long", "Without this, one that is longer than the ejection port jams the gun."),
            new("spawner_any_round", "Rounds", "Item spawner fills with any round", "For any magazine, clip or gun."),

            new("any_magazine", "Magazines and clips", "Any magazine in any gun", ""),
            new("magazine_snap", "Magazines and clips", "How a wrong magazine goes in", "") { Options = [new("2", "All the way"), new("1", "Starts, you push it"), new("0", "No pull")] },
            new("magazine_release_button", "Magazines and clips", "A or X releases a wrong magazine", "On the hand that holds the gun."),
            new("any_clip", "Magazines and clips", "Any clip in any gun", ""),

            new("any_mount", "Attachments", "Any attachment on any mount", "Rails, threads and special mounts."),
            new("stack_attachments", "Attachments", "Attachments on top of each other", "Several sights in one place, no gaps on the rail, a second suppressor on the same thread."),
            new("muzzle_chain", "Attachments", "Threads on suppressors", "Puts a thread on the front of every muzzle device, so another one fits on it."),

            new("pocket_any_size", "Pockets", "Any size fits in a pocket", ""),
            new("pocket_anything", "Pockets", "Anything fits in a pocket", "Also what the game never lets you put there."),

            new("recoil_scale", "Recoil", "Recoil of semi-automatic and automatic guns", "In percent, with any round. Wrong rounds use both strengths together."),
            new("foreign_recoil", "Recoil", "Wrong rounds keep their own recoil", "Off, they kick like the gun’s own rounds."),
            new("foreign_recoil_scale", "Recoil", "Recoil of wrong rounds", "In percent. Needs “Wrong rounds keep their own recoil”."),

            new("full_auto", "Full auto", "Full auto for every gun", "Hold the trigger of a gun that has no full auto of its own. Not with the safety on."),
            new("full_auto_burst", "Full auto", "Shots for each pull", "0 fires as long as you hold the trigger.") { Min = 2, Max = 10, ZeroToo = true },
            new("full_auto_rpm", "Full auto", "Most rounds a minute", "0 fires as fast as the bolt moves.") { Min = 120, Max = 1200, ZeroToo = true },

            new("log_hits", "Finding faults", "Uses written to the log", "How many for each feature. 0 writes none."),
        ],
        ["h3mp2"] =
        [
            new("mode", "Connection", "This game", "", "join") { Options = [new("join", "Joins a server"), new("host", "Is the server"), new("off", "Plays alone")] },
            new("ip", "Connection", "Server address", "", "127.0.0.1") { IsText = true },
            new("port", "Connection", "Server port", "", "7777") { Min = 1, Max = 65535 },
            new("name", "You", "Your name", "Shown above your head, up to 32 characters.", "") { IsText = true },
            new("nick_color", "You", "Colour of your name", "Like #ffcc00. Empty is white.", "") { IsText = true },
            new("lang", "You", "Language in the game", "", "en")
                { Options = [new("en", "English"), new("de", "Deutsch"), new("es", "Español"), new("pl", "Polski"), new("ru", "Русский")] },

            new("labels", "What you see", "Names above players", "", "1"),
            new("label_size", "What you see", "Size of the names", "In percent.", "100") { Min = 50, Max = 200 },
            new("label_far", "What you see", "Hide names further away than", "In metres. 0 shows them at any distance.", "0") { Min = 0, Max = 500 },
            new("nick_colors", "What you see", "Colours of other names", "", "1"),
            new("clothes", "What you see", "Clothes of other players", "", "1"),
            new("avatar_hitbox", "What you see", "Hitboxes of other players", "", "1"),
            new("notify", "What you see", "Notices in the game", "Such as who joined or left.", "1"),
            new("wristmenu", "What you see", "H3MP2 on the wrist menu", "", "1"),
            new("menu_style", "What you see", "Look of the wrist menu", "", "classic") { Options = [new("classic", "Grey"), new("bunker", "Bunker")], Since = "1.2.0" },
            new("menu_accent", "What you see", "Colour of the wrist menu", "Like #66aaff. Empty is the usual one.", "") { IsText = true },

            new("raid", "Host’s rules: what is shared", "Raids", "You follow whoever starts one first.", "1"),
            new("level_sync", "Host’s rules: what is shared", "The level", "Doors, lasers, the alarm and broken things.", "1"),
            new("loot_sync", "Host’s rules: what is shared", "Loot", "What one player takes is gone for everybody.", "1"),
            new("enemies", "Host’s rules: what is shared", "Enemies", "Everybody sees and fights the same ones.", "1"),
            new("enemies_raid", "Host’s rules: what is shared", "Enemies in raids", "Needs “Enemies”.", "1"),
            new("items", "Host’s rules: what is shared", "Items lying around", "", "1"),
            new("spawned", "Host’s rules: what is shared", "Items from the terminal at once", "Off, others see one only after it was held.", "1"),
            new("give", "Host’s rules: what is shared", "Take items out of a hand", "", "1"),
            new("snatch", "Host’s rules: what is shared", "Take guns others hold", "Also work the bolt of their gun.", "1") { Since = "1.2.0" },
            new("shots", "Host’s rules: what is shared", "Shots", "", "1"),
            new("sounds", "Host’s rules: what is shared", "Gun sounds", "", "1"),
            new("rounds", "Host’s rules: what is shared", "Rounds", "", "1"),
            new("hits", "Host’s rules: what is shared", "Bullets", "", "1"),
            new("blasts", "Host’s rules: what is shared", "Explosions", "", "1"),
            new("slowmo", "Host’s rules: what is shared", "Slow motion", "Slows everyone.", "1"),

            new("pvp", "Host’s rules: damage", "Friendly fire", "Bullets of other players hurt you.", "1"),
            new("pvp_melee", "Host’s rules: damage", "Melee hurts players", "Needs “Friendly fire”.", "1"),
            new("pvp_grenades", "Host’s rules: damage", "Grenades of others hurt you", "Needs “Friendly fire”.", "1"),
            new("wounds", "Host’s rules: damage", "Wounds on players", "Blood and a wound where someone was hit.", "1"),
            new("melee_damage", "Host’s rules: damage", "Strength of melee between players", "In percent.", "100") { Min = 25, Max = 300 },
            new("damage_taken", "Host’s rules: damage", "Damage players take", "In percent.", "100") { Min = 25, Max = 300 },
            new("enemy_health", "Host’s rules: damage", "Health of enemies", "In percent, in raids.", "100") { Min = 50, Max = 300 },
            new("enemy_hearing", "Host’s rules: damage", "Enemies hear every player", "", "1"),

            new("sentry", "Reports", "Send reports to H3MP2’s author", "The mod sends lines of its log over the internet.", "1"),
            new("log_detail", "Reports", "More detail in reports", "", "0") { Since = "1.2.0" },
        ],
    };
}
