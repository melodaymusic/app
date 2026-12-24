using MelodayMusic.Core.Taste;

namespace MelodayMusic.Core.Playlists;

/// <summary>A playlist for one musical scene: songs with any of its genres or styles, released in its years.</summary>
public sealed record Scene(PlaylistRecipe Recipe, int FirstYear, int LastYear, IReadOnlySet<string> Genres)
{
    public bool HasYears => FirstYear > 0 || LastYear < Scenes.Now;
}

/// <summary>
/// A library of playlists for musical scenes. Nobody sees them all: one is made only when the library has enough of its songs and
/// the listener really plays them.
/// </summary>
public static class Scenes
{
    /// <summary>The end year of a scene that's still going.</summary>
    public const int Now = 9999;

    public const int Most = 16;
    public const int FewestPlays = 12;
    public const int FewestArtists = 4;
    public const double SmallestShare = 0.02;

    /// <summary>How far below its share of the library a scene's share of the plays may fall.</summary>
    public const double SmallestLift = 0.75;

    public static IReadOnlyList<Scene> All { get; } =
    [
        // Rock, punk and metal
        Of("jukebox-hop", "Jukebox Hop", "Rock and roll, doo-wop and rockabilly for the soda fountain.", 1953, 1963,
            "Rock & Roll", "Early Rock & Roll", "Doo Wop", "Doo-Wop", "Rockabilly", "Rock & Roll/Roots", "Teen Idols"),
        Of("mods-and-rockers", "Mods and Rockers", "Beat groups, sharp suits and Merseybeat.", 1962, 1968,
            "British Invasion", "Merseybeat", "Mod", "Beat Music", "Early British Pop/Rock", "Freakbeat"),
        Of("flower-power", "Flower Power", "Psychedelic pop and rock from the summers around 1967.", 1965, 1971,
            "Psychedelic", "Psychedelic Rock", "Psychedelic Pop", "Psychedelic/Garage", "Acid Rock", "Sunshine Pop", "Baroque Pop"),
        Of("canyon-songs", "Canyon Songs", "Folk rock and songwriters from the hills above Los Angeles, and everyone they inspired.", 1967, 1978,
            "Folk Rock", "Folk-Rock", "Country Rock", "Country-Rock", "Laurel Canyon", "Singer/Songwriter", "Singer-Songwriter", "Classic Singer-Songwriter"),
        Of("side-long", "Side-Long Epics", "Progressive rock with more ideas than one side of vinyl can hold.", 1969, 1981,
            "Prog-Rock", "Prog Rock", "Progressive Rock", "Art Rock", "Symphonic Prog", "Canterbury Scene", "Krautrock", "Kraut Rock"),
        Of("southern-fried", "Southern Fried", "Southern rock, slide guitars and long outros.", 1969, 1984,
            "Southern Rock", "Boogie Rock", "Swamp Rock"),
        Of("lighters-up", "Lighters Up", "Arena rock with choruses built for the back row.", 1974, 1990,
            "Arena Rock", "Album Rock", "AOR", "Hard Rock", "Classic Rock", "Heartland Rock"),
        Of("yacht-club", "Yacht Club", "Soft rock so smooth it needs a captain's hat.", 1975, 1985,
            "Soft Rock", "Yacht Rock", "Smooth Rock", "Mellow Gold", "Blue-Eyed Soul"),
        Of("three-chords", "Three Chords", "First-wave punk, over in two minutes.", 1974, 1984,
            "Punk", "Punk Rock", "British Punk", "New York Punk", "American Punk", "Classic Punk", "Hardcore Punk", "L.A. Punk"),
        Of("black-eyeliner", "Black Eyeliner", "Post-punk, goth and darkwave.", 1978, 1993,
            "Goth", "Goth Rock", "Gothic Rock", "Post-Punk", "Dark Wave", "Darkwave", "Coldwave", "Cold Wave"),
        Of("denim-and-leather", "Denim and Leather", "Heavy metal and thrash from the years it ruled.", 1978, 1995,
            "Heavy Metal", "Thrash Metal", "Thrash", "Speed Metal", "Speed/Thrash Metal", "British Metal", "New Wave of British Heavy Metal", "Groove Metal"),
        Of("big-hair", "Big Hair", "Glam metal, power ballads and a lot of hairspray.", 1981, 1992,
            "Hair Metal", "Glam Metal", "Pop-Metal", "Pop Metal", "Hair Metal Ballad", "Sleaze Rock"),
        Of("college-radio", "College Radio", "Jangly, left-of-the-dial rock before it was called alternative.", 1980, 1992,
            "College Rock", "Jangle Pop", "Paisley Underground", "American Underground", "Indie Pop"),
        Of("pedalboard", "Pedalboard", "Shoegaze and dream pop, washed in reverb.", 1986, Now,
            "Shoegaze", "Dream Pop", "Shoegaze and Dream Pop", "Nu Gaze", "Space Rock"),
        Of("flannel", "Flannel Season", "Grunge and everything it dragged onto the radio.", 1988, 1998,
            "Grunge", "Post-Grunge", "Seattle Sound"),
        Of("riot-grrrl", "Riot Grrrl", "Girls to the front.", 1990, 2002, "Riot Grrrl", "Queercore"),
        Of("cool-britannia", "Cool Britannia", "Britpop and the bands that came in on its coat-tails.", 1992, 2001,
            "Britpop", "Madchester", "Baggy", "UK Guitar Anthems"),
        Of("skate-video", "Skate Video", "Skate punk and ska-punk at full speed.", 1992, 2005,
            "Skate Punk", "Ska-Punk", "Ska Punk", "Punk Revival", "Third Wave Ska Revival", "Ska Revival", "SoCal Punk"),
        Of("nu-metal", "Baggy Jeans", "Nu metal and rap rock, downtuned and loud.", 1995, 2006,
            "Nu Metal", "Nu-Metal", "Rap-Metal", "Rap Metal", "Rap-Rock", "Rap Rock", "Alternative Metal", "Funk Metal"),
        Of("emo-phase", "Emo Phase", "Emo and pop punk. It was never a phase.", 1999, 2013,
            "Emo", "Emo-Pop", "Emo Pop", "Pop Punk", "Punk-Pop", "Punk Pop", "Screamo", "Post-Hardcore", "Neon Pop Punk"),
        Of("midwest-emo", "Twinkly Guitars", "Midwest emo, open tunings and long song titles.", 1994, Now, "Midwest Emo", "Emo Revival"),
        Of("indie-sleaze", "Indie Sleaze", "Skinny ties, dance-punk and flash photography.", 2001, 2012,
            "Garage Rock Revival", "New Wave/Post-Punk Revival", "Post-Punk Revival", "Dance-Punk", "Dance Punk", "Electroclash", "Indie Electronic", "Indietronica", "Indie Dance", "New Rave"),
        Of("breakdowns", "Breakdowns", "Metalcore and deathcore, chorus then chaos.", 2002, Now,
            "Metalcore", "Deathcore", "Melodic Metalcore", "Djent", "Melodic Hardcore"),
        Of("stomp-and-clap", "Stomp and Clap", "Banjos, big choruses and waistcoats.", 2007, 2017,
            "Indie Folk", "Folk-Pop", "Folk Pop", "Stomp and Holler", "New Americana"),
        Of("bedroom-pop", "Bedroom Pop", "Hazy, home-made songs that sound like a secret.", 2012, Now, "Bedroom Pop", "Lo-Fi Indie", "Indie Pop"),
        Of("stoner-fuzz", "Fuzz Worship", "Stoner and doom, slow and enormous.", 1990, Now, "Stoner Rock", "Stoner Metal", "Doom Metal", "Sludge Metal", "Sludge", "Desert Rock"),
        Of("extreme-metal", "Blast Beats", "Death and black metal, no apologies.", 1986, Now,
            "Death Metal", "Black Metal", "Melodic Death Metal", "Technical Death Metal", "Death Metal/Black Metal", "Symphonic Black Metal", "Grindcore"),

        // Pop, dance and electronic
        Of("disco-ball", "Disco Ball", "Strings, hi-hats and a floor that lights up.", 1974, 1983,
            "Disco", "Post-Disco", "Euro-Disco", "Italo Disco", "Italo-Disco", "Boogie", "Hi-NRG"),
        Of("neon-eighties", "Neon Eighties", "New wave and synth-pop with the collar turned up.", 1979, 1989,
            "New Wave", "Synth Pop", "Synth-Pop", "Synthpop", "New Romantic", "Sophisti-Pop"),
        Of("rave-flyer", "Rave Flyer", "Acid house, breakbeat and techno from a field off the motorway.", 1987, 1997,
            "Acid House", "Rave", "Breakbeat", "Techno", "Detroit Techno", "Hardcore Techno", "Jungle", "Jungle/Drum'n'Bass", "Chicago House", "Classic House"),
        Of("euro-night", "Euro Night", "Eurodance keyboards and choruses you can't get rid of.", 1989, 2003, "Eurodance", "Euro-Dance", "Europop", "Euro-Pop", "Italo Dance", "Bubblegum Dance"),
        Of("dusty-samples", "Dusty Samples", "Trip-hop and downtempo for after dark.", 1991, 2006, "Trip-Hop", "Trip Hop", "Downtempo", "Down-Tempo", "Acid Jazz", "Illbient"),
        Of("superstar-djs", "Superstar DJs", "Big beat and festival-tent electronica.", 1995, 2004, "Big Beat", "Electronica", "Progressive House", "Funky Breaks"),
        Of("sunrise-set", "Sunrise Set", "Trance with its hands in the air.", 1994, 2012, "Trance", "Progressive Trance", "Uplifting Trance", "Vocal Trance", "Goa Trance", "Psytrance", "Ibiza"),
        Of("filter-house", "Filter House", "French touch: looped, filtered and very pleased with itself.", 1995, 2010, "French Touch", "French House", "Filter House"),
        Of("garage-hours", "Garage Hours", "UK garage and two-step, straight off pirate radio.", 1996, 2008,
            "UK Garage", "2-Step", "2-Step/British Garage", "2 Step", "Speed Garage", "Bassline"),
        Of("pirate-radio", "Pirate Radio", "Grime, from the tower block roof to the top ten.", 2002, Now, "Grime"),
        Of("teen-pop", "Poster on the Wall", "Boy bands, girl groups and teen pop at its peak.", 1995, 2005, "Teen Pop", "Boy Band", "Boy Bands", "Girl Group", "Girl Groups", "Bubblegum Pop"),
        Of("rollers", "Rollers", "Drum and bass, 174 beats a minute.", 1994, Now, "Drum and Bass", "Drum & Bass", "Drum 'n' Bass", "Drum'n'Bass", "Liquid Funk", "Jungle", "Jungle/Drum'n'Bass", "Neurofunk"),
        Of("sub-weight", "Sub Weight", "Dubstep and UK bass, best on big speakers.", 2003, 2016, "Dubstep", "UK Bass", "Brostep", "Future Garage", "Post-Dubstep"),
        Of("main-stage", "Main Stage", "Festival EDM, one drop after another.", 2009, 2018, "EDM", "Electro House", "Big Room", "Big Room House", "Future Bass", "Tropical House", "Complextro"),
        Of("night-grid", "Night Grid", "Synthwave for a city that only exists on VHS.", 2007, Now, "Synthwave", "Retrowave", "Outrun", "Vaporwave", "Chillwave"),
        Of("sugar-rush", "Sugar Rush", "Hyperpop, pitched up and blown out.", 2014, Now, "Hyperpop", "PC Music", "Digicore", "Bubblegum Bass"),
        Of("k-pop", "K-Pop Marathon", "K-pop from every generation of idols.", 1996, Now, "K-Pop", "Korean Pop", "K-Pop Boy Group", "K-Pop Girl Group"),

        // Hip-hop, R&B, soul and funk
        Of("sixties-soul", "Sweet Sixties Soul", "Girl groups, horn sections and handclaps on every beat.", 1960, 1972, "Motown", "Soul", "Southern Soul", "Northern Soul", "Chicago Soul", "Deep Soul", "Pop-Soul", "Early R&B"),
        Of("on-the-one", "On the One", "Funk that puts everything on the first beat.", 1967, 1983, "Funk", "P-Funk", "Deep Funk", "Jazz-Funk", "Jazz Funk"),
        Of("satin-sheets", "Satin Sheets", "Slow jams and quiet storm, lights low.", 1975, 2005, "Quiet Storm", "Slow Jam", "Slow Jams", "Smooth Soul", "Philly Soul"),
        Of("new-jack", "New Jack Swing", "Hip-hop drums, R&B harmonies and very wide trousers.", 1987, 1995, "New Jack Swing", "Swingbeat"),
        Of("boom-bap", "Boom Bap", "Golden age hip-hop: hard drums and dusty loops.", 1986, 1999,
            "Golden Age", "Golden Age Hip Hop", "Boom Bap", "East Coast Rap", "East Coast Hip-Hop", "East Coast Hip Hop", "Old-School Rap", "Old School Hip Hop", "Jazz-Rap", "Jazz Rap"),
        Of("west-coast-cruise", "West Coast Cruise", "G-funk and West Coast rap with the top down.", 1988, 2005,
            "West Coast Rap", "West Coast Hip-Hop", "West Coast Hip Hop", "G-Funk", "G Funk", "Hyphy"),
        Of("backpack-rap", "Backpack Rap", "Underground and conscious hip-hop for people who read the liner notes.", 1996, 2010,
            "Underground Rap", "Underground Hip-Hop", "Underground Hip Hop", "Alternative Rap", "Alternative Hip-Hop", "Alternative Hip Hop", "Political Rap", "Conscious Hip-Hop", "Conscious Hip Hop"),
        Of("dirty-south", "Dirty South", "Southern rap, crunk and bounce.", 1995, 2010,
            "Southern Rap", "Southern Hip-Hop", "Southern Hip Hop", "Dirty South", "Dirty South Rap", "Crunk", "Bounce", "Atlanta Hip-Hop", "Houston Hip-Hop", "Memphis Hip-Hop", "New Orleans Hip-Hop"),
        Of("ringtone-era", "Ringtone Era", "Rap and R&B hits from when your phone flipped open.", 2002, 2010,
            "Pop-Rap", "Pop Rap", "Contemporary R&B", "Urban", "Crunk", "Urban Contemporary", "Party Rap"),
        Of("neo-soul", "Incense and Rhodes", "Neo-soul with warm keys and nowhere to be.", 1995, 2015, "Neo-Soul", "Neo Soul"),
        Of("eight-oh-eights", "Eight-Oh-Eights", "Trap drums and low, low bass.", 2010, Now, "Trap", "Trap (Rap)", "Trap Rap", "Drill", "Rage Rap", "Plugg", "UK Drill", "New York Drill"),
        Of("upload-era", "Upload Era", "Emo rap and cloud rap, posted straight from the bedroom.", 2011, 2022, "Emo Rap", "Cloud Rap", "SoundCloud Rap", "Lo-Fi Rap"),
        Of("left-on-read", "Left on Read", "Alternative R&B for texts you shouldn't send.", 2010, Now, "Alternative R&B", "Alt R&B", "Indie R&B", "PBR&B", "Alternative/Indie R&B"),
        Of("lo-fi-desk", "Lo-Fi Desk", "Lo-fi beats for getting things done.", 2010, Now, "Lo-Fi Beats", "Lofi Beats", "Lo-Fi Hip Hop", "Lofi Hip Hop", "Chillhop", "Instrumental Hip-Hop"),

        // Country and roots
        Of("juke-joint", "Juke Joint", "Delta, Chicago and electric blues.", 1925, 1975, "Blues", "Delta Blues", "Chicago Blues", "Electric Blues", "Modern Electric Blues", "Country Blues", "Jump Blues"),
        Of("honky-tonk", "Honky Tonk", "Steel guitars, heartache and a bar tab.", 1940, 1972, "Honky Tonk", "Honky-Tonk", "Traditional Country", "Classic Country", "Bakersfield Sound", "Nashville Sound/Countrypolitan", "Countrypolitan"),
        Of("outlaws", "Outlaws", "Outlaw country that never asked Nashville.", 1969, 1986, "Outlaw Country", "Progressive Country"),
        Of("boots-and-denim", "Boots and Denim", "The radio country of the nineties.", 1988, 2003, "Contemporary Country", "Neo-Traditionalist Country", "New Traditionalist Country", "Country-Pop", "Country Pop", "Country"),
        Of("tailgate", "Tailgate", "Country for trucks, lakes and long weekends.", 2005, Now, "Contemporary Country", "Bro-Country", "Country-Pop", "Country Pop"),
        Of("back-roads", "Back Roads", "Alt-country, Americana and red dirt.", 1990, Now, "Alternative Country", "Alt-Country", "Alternative Country-Rock", "Americana", "Red Dirt", "Red Dirt Country", "Outlaw Country"),
        Of("front-porch", "Front Porch", "Bluegrass and old-time picking.", 0, Now, "Bluegrass", "Progressive Bluegrass", "Old-Time", "Traditional Bluegrass", "Newgrass"),

        // Reggae, Latin, African and South Asian
        Of("roots-and-culture", "Roots and Culture", "Roots reggae, rocksteady and dub.", 1966, 1985, "Roots Reggae", "Rocksteady", "Dub", "Reggae", "Lovers Rock"),
        Of("sound-system", "Sound System", "Dancehall and ragga, loud enough to move the zinc.", 1984, 2014, "Dancehall", "Ragga", "Contemporary Reggae", "Reggae Fusion"),
        Of("salsa-dura", "Salsa Dura", "Hard salsa, big horns and boogaloo.", 1965, 1988, "Salsa", "Classic Salsa", "Boogaloo", "Latin Soul", "Mambo", "Son"),
        Of("bossa-evenings", "Bossa Evenings", "Bossa nova and Brazilian classics.", 1958, 1982, "Bossa Nova", "MPB", "Samba", "Tropicália", "Brazilian Pop", "Brazilian Jazz"),
        Of("rock-en-espanol", "Rock en Español", "Rock from Buenos Aires to Mexico City to Madrid.", 1980, 2010, "Rock en Español", "Latin Rock", "Rock Argentino", "Latin Alternative", "Rock Nacional", "Punk en Español"),
        Of("perreo", "Perreo", "Reggaeton and Latin urban, all night.", 2002, Now, "Reggaeton", "Urbano Latino", "Latin Urban", "Latin Trap", "Dembow", "Latin Hip Hop"),
        Of("corridos", "Corridos", "Corridos, banda and norteño, old and new.", 0, Now, "Corrido", "Corridos", "Corridos Tumbados", "Banda", "Norteño", "Regional Mexican", "Sierreño", "Musica Mexicana"),
        Of("lagos-weekend", "Lagos Weekend", "Afrobeats for a party that starts at midnight.", 2009, Now, "Afrobeats", "Nigerian Pop", "Nigerian Afropop", "Afropop", "Azonto", "Alté"),
        Of("log-drums", "Log Drums", "Amapiano, gqom and South African house.", 2012, Now, "Amapiano", "Gqom", "Afro House", "South African House", "Mzansi House"),
        Of("highlife-nights", "Highlife Nights", "Afrobeat, highlife and long horn lines.", 1965, 1988, "Afrobeat", "Afro-Beat", "Highlife", "Afro-Funk", "Afro-Pop", "Soukous"),
        Of("bollywood-nights", "Bollywood Nights", "Film songs from the big years of the soundtrack cassette.", 1988, 2012, "Bollywood", "Filmi", "Hindi Pop", "Modern Bollywood", "Indian Pop"),
        Of("bhangra", "Bhangra Floor", "Bhangra and Punjabi pop with the dhol up front.", 1985, Now, "Bhangra", "Punjabi", "Punjabi Pop", "Desi Pop", "Desi Hip Hop"),

        // Jazz, stage and screen
        Of("supper-club", "Supper Club", "Crooners and standards, white tablecloths included.", 1940, 1968, "Traditional Pop", "Vocal Jazz", "Standards", "Adult Standards", "Vocal Pop", "Crooners", "Great American Songbook"),
        Of("smoky-room", "Smoky Room", "Hard bop and cool jazz from the great years.", 1950, 1969, "Hard Bop", "Bop", "Bebop", "Cool", "Cool Jazz", "Modal Music", "Modal Jazz", "Post-Bop", "Soul Jazz", "Soul-Jazz"),
        Of("new-jazz", "New Jazz", "Jazz from now, borrowing from everywhere.", 2010, Now, "Contemporary Jazz", "Nu Jazz", "Jazztronica", "UK Jazz", "UK Contemporary Jazz", "Modern Jazz"),
        Of("curtain-call", "Curtain Call", "Show tunes, from overture to eleven o'clock number.", 0, Now, "Musicals", "Musical", "Musical Theater", "Musical Theatre", "Show Tunes", "Show/Musical", "Cast Recordings", "Broadway", "Classic Broadway", "Modern Broadway"),
        Of("end-credits", "End Credits", "Film scores for walking home like it's the last scene.", 0, Now, "Film Score", "Original Score", "Film Scores", "Cinematic Classical", "Score"),
        Of("save-point", "Save Point", "Video game music for the long way round.", 0, Now, "Video Game Music", "Video Game", "VGM", "Game Soundtrack", "Chiptune"),
        Of("opening-theme", "Opening Theme", "Anime openings and the bands behind them.", 0, Now, "Anime", "Anime Music", "Anime Rock", "Anisong"),
        Of("tokyo-nights", "Tokyo Nights", "J-pop, J-rock and city pop.", 1975, Now, "J-Pop", "J-Rock", "Japanese Pop", "Japanese Rock", "City Pop", "Japanese City Pop"),
        Of("praise-break", "Praise Break", "Gospel and worship.", 0, Now, "Gospel", "Contemporary Gospel", "Traditional Gospel", "Black Gospel", "Worship", "Praise & Worship", "Contemporary Christian", "CCM"),
    ];

    private static readonly Dictionary<string, PlaylistRecipe> ById = All.ToDictionary(s => s.Recipe.Id, s => s.Recipe, StringComparer.Ordinal);

    public static PlaylistRecipe? RecipeOf(string id) => ById.GetValueOrDefault(id);

    /// <summary>The songs that belong to a scene. Tags are normalised with <see cref="GenreEssentials.Normalize"/>.</summary>
    public static IReadOnlyList<PlaylistCandidate<T>> Songs<T>(Scene scene, IReadOnlyList<PlaylistCandidate<T>> library,
        Func<T, IReadOnlySet<string>> tagsOf, Func<T, int?> yearOf) =>
        library.Where(c => scene.Genres.Overlaps(tagsOf(c.Item)) && (!scene.HasYears
            || (yearOf(c.Item) is { } year && year >= scene.FirstYear && year <= scene.LastYear
                && !string.Equals(c.Artist, "Various Artists", StringComparison.OrdinalIgnoreCase)))).ToList();

    /// <summary>
    /// How much a scene is yours, or null when it isn't: it needs enough plays, by enough artists, making up enough of what you play.
    /// A small scene you play a lot beats a big one you play as much as anyone would.
    /// </summary>
    public static double? Affinity(IReadOnlySet<string> songs, int librarySize, IReadOnlyList<TimedPlay> plays)
    {
        if (songs.Count == 0 || librarySize == 0) return null;
        var total = plays.Sum(p => (double)p.Weight);
        var own = plays.Where(p => songs.Contains(p.Key)).ToList();
        if (total <= 0 || own.Count < FewestPlays) return null;
        if (own.Select(p => p.Artist).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Count() < FewestArtists) return null;
        var share = own.Sum(p => (double)p.Weight) / total;
        var expected = songs.Count / (double)librarySize;
        return share < SmallestShare || share < expected * SmallestLift ? null : share / Math.Sqrt(expected);
    }

    private static Scene Of(string id, string title, string description, int first, int last, params string[] genres) =>
        new(new(id, title, description, [], [], null, PlaylistShelf.Scene), first, last,
            genres.Select(GenreEssentials.Normalize).ToHashSet(StringComparer.Ordinal));
}
