# Changelog

## 0.101.0

New
- Eleven new visualizers: Daybreak, Groove, Contour, Weave, Flock, Whirl, Strings, Maze, Billow, Blocks and Echoes. They take their colours from the artwork.
- Daybreak's sun rises and sets over the length of the song. Groove cuts a record as the song plays, so every song leaves its own pattern.
- Growing Up, a shelf in Made for You with up to 14 playlists made from your birthday. There's a party playlist for your generation (Millennial Party, Gen X Party and so on), plus School Disco, First Crush, First Car, Big Nights Out and more, each with songs from the years you were that age. Like the other birthday playlists, they're made on this PC.
- Your Scenes, a shelf of playlists for the corners of music you play most, from Emo Phase and Boom Bap to Yacht Club and Bossa Evenings. There are more than 80, and you only see the ones that match what you listen to, up to 16 at a time.
- Made by Meloday playlists can be scheduled on Pulse. They're at the top of the Playlists list in Add to Pulse, and each airing plays that week's edition.
- Search finds radio stations, mixes and Meloday's own playlists by name, alongside your library.

Changed
- Birthday playlists leave out best-ofs, remasters and live albums, since their year isn't when the song came out.
- The Meloday mark on generated covers adjusts to what's behind it. Where it would fade into the picture, it moves to a lighter or deeper shade of its own colour, just far enough to show without standing out.
- Radio covers that are too pale for white text take a deeper shade of their colour, so the name and Radio label stay white and easy to read.
- Radio cover photos sit in the centre inside three thin rings, in a shade picked from the cover's colour.
- Star sign covers centre their artwork, with room for a two-line name underneath.
- Colour blends and tints are worked out in OKLab, so gradients stay bright in the middle and tints keep their hue.
- Chill, Club, genre, style and mood stations use Meloday's song analysis to leave out songs that clearly don't fit and add ones that do. Songs that haven't been analysed yet still go by their tags.
- Genre, style, mood and decade station lists show every station and load more as you scroll. Before, they stopped at 120.

Fixed
- The Home glow and Meloday halo show their intended colours. A colour conversion error had pushed warm glows toward grey-blue.
- If a station list can't load, Meloday says so and offers Retry instead of showing an empty page.
- Pages, downloads and lyrics no longer load forever when a server stops answering part way. Meloday gives up after a short wait, and one stuck download doesn't hold up the rest.
- If the connection drops while a page is loading, Meloday says your Plex server can't be reached instead of showing a vague message.
- With AutoMix or a visualizer on, losing the connection during a song pauses it with a message, so you can pick up where it stopped. Before, Meloday moved on and counted the song as finished.
- With AutoMix or a visualizer on, a song that plays to its end moves on by one song only.
- Your listening history is kept if another program is using its file when Meloday starts.
- Muted songs, station feedback, duplicates, lyric timings and plays waiting for Last.fm are saved more safely, and a damaged file is kept for recovery.
- The key for your Plex server is only sent to that server.
- Songs only play from the Plex server you're connected to, and lyrics and artist logos are kept apart for each server.
- Meloday's log leaves out more private details. Logs from older versions are cleared once.
- Casting asks for a new pass after you switch Plex servers. Pick the device again to carry on.
- Playlist files with very long gaps open quickly, and song names that start with a symbol such as = stay as text in a spreadsheet.

## 0.100.2

Changed
- AutoMix uses plain volume blends without transition effects. Tempo changes are limited to 3% per song, and available vocal timing determines how much the songs overlap.
- Settings panes are centred within the content area in wide windows.

Fixed
- Downloads keep their source server when queued and no longer collide across Plex servers with the same song ID.
- Cancelled playback loads release their decoders. Repeat One, stop-after-song and transition-setting changes cancel prepared mixes.
- Plex playlist updates read every page before reordering, including playlists longer than 200 songs.
- Weather requests time out and discard results for a location that has changed. Made for You keep preferences stay with their library.
- Import matching avoids substituting different named live performances, and previews show the matched songs.
- Damaged saved-state files are preserved for recovery, and a damaged history header no longer hides valid plays.
- Fixed a native Home-screen crash and reduced temporary allocations during library analysis.
- Local builds identify themselves separately from published releases, so update checks compare the correct versions.

## 0.100.1

New
- Design your own playlist covers. Choose Design Cover from a playlist's or collection's menu and pick a colour, a gradient, one of your photos, an artist's photo or backdrop, or a grid of album covers or artist photos for the background. The name and label sit where they do on Meloday's own covers, edge bars included, so you can match them or go your own way with five typefaces, any size and three positions. Then add graphics from 88 music, mood, weather and everyday icons that you can drag, resize, turn, fill and colour. Every colour comes from the Meloday palette. The cover goes to Plex, so every Plex app shows it, and Meloday remembers the design so you can change it later.

Changed
- The Sounds Like heading in Search shows what you typed, like Sounds Like “cool winter”, instead of how Meloday split it up. A playlist you make from it gets the same name.
- Search knows that "cool winter", "cool weather", "chilly" and "icy" mean Winter, so stylish-cool songs don't get mixed in.
- Meloday stays tidy while it's open, not just when it starts. Every few hours it removes covers drawn by older versions, trims the artwork and cover caches to their limits, and keeps the Last.fm chart reader's web cache small. On a library that's been around a while, that frees a few hundred MB. Your song analysis, taste and history are never touched.
- Settings > Storage shows everything the cache holds, including your song analysis, and Clear Cache clears drawn covers too.

Fixed
- Song analysis now works on PCs that don't already have Microsoft's Visual C++ runtime. Meloday brings its own copy, so a fresh Windows install no longer gets stuck retrying.

## 0.100.0

New
- Share a playlist: choose Share Playlist from its menu to save it as an M3U8 file, a spreadsheet or a plain list, or copy it. It works for your own playlists, Meloday, Made by Meloday playlists, Essentials and the Last.fm Top 100. Only song names and lengths are shared, never your files or where they're kept.
- Import a playlist: choose Import on the Playlists page, drop a file there or paste a list of songs. Meloday finds the songs in your library and shows which ones you don't have before it makes the playlist. It reads M3U, M3U8, XSPF, CSV and text, including playlists exported from streaming services with tools like Exportify, Soundiiz and TuneMyMusic.
- Your day, your hours: set when each part of the day starts in Settings > Meloday, so Evening can start at 5 PM or at midnight. Meloday, its cover and the time-of-day rows all follow.
- Meloday updates itself. When there's a new version, Update Available shows up in the sidebar with what's new. Download it, install it, and Meloday opens again by itself. You can also check in Settings > About, or turn the automatic check off.
- Three new weekly playlists of 30 songs on Made for You, under Your Week. My Obsessions has the songs you can't stop playing, and a song stays only if you keep playing it. My Echo Chamber brings back old favourites you haven't heard in a while, each resting eight weeks between turns. My Discoveries has songs from your library you've never played, mostly by artists new to you, and all 30 change every week.
- Plays from Meloday, mixes, radio and Made by Meloday playlists don't count toward My Obsessions. Plays in other Plex apps do.
- When there isn't enough listening to fill a list by its usual rules, its description says which rule gave a little. Each description also names the artist on the cover and the day the list was made.
- Home has a slow glow at the top in the colours of the current Meloday cover, drifting with the page as you scroll.
- Trends has Monthly Replay: a cover for every month you've listened, each with the photo of one of that month's top artists. Pick a month to see how it went next to the month before. Back takes you to the covers, then to Trends.
- Trends has a new layout. Each period opens with your listening time and a chart of it, then your top artists, songs and albums side by side, with arrows on the ones that moved. Show Top 10 opens all three.
- Pick a song in Top Songs to play from there down the chart.
- Share turns any Trends period or Monthly Replay month into a picture to post. There are five styles: Portrait (your top artist's photo), Sunburst (your day as a sun), Lineup (your top artists as a festival poster), Record (your top songs) and Collage (your top album covers). Pick story or square and one of seven colours, then save it as a PNG or copy it. The picture is made on your PC and isn't uploaded anywhere.
- Highlights picks out up to three moments from each period, like your 1,000th play, the song you couldn't stop playing in one day, the artist you came back to after months away or your longest session. More Numbers at the bottom has the rest, such as first listens and how far back your music goes.
- How You Listened shows your genres, decades, times of day and days of the week, one chart at a time. Genres, release years and countries come from your Plex library, read in the background the first time you open Trends.
- Artist, tag and built mixes, radio stations and artist Essentials can be kept on Plex too. Choose Keep on Plex from a mix's menu, or the button on an Essentials page, and it becomes a Plex playlist that other Plex apps can play. Mixes get a fresh run of songs every day. Each one goes over with its Meloday cover.
- Meloday Music now notes the songs you skip and the ones you hear through, for More Numbers in Trends. Skips don't count as plays anywhere else.

Changed
- Meloday is now made from your taste profile, more like a daylist. About half of each mix is songs you keep coming back to at this time of day and on this kind of day. The rest is songs you haven't been playing that fit the same moment by artist, genre, mood and sound. Adventure in Settings moves the balance.
- Last night's listening shapes tonight's Meloday right away, and a song you play at 8:59 counts towards the 9:00 mix. Songs you play on lots of different days count more than one long binge.
- Plays from anything marked "Don't use for my taste profile" no longer shape Meloday, and muted songs and artists stay out of it.
- The time-of-day rows on Home and Made for You, such as For This Evening and Monday Evening, and the time-of-day mixes now come from your taste profile too, so they show what belongs to this part of your day.
- Each Meloday is drawn fresh, so the same part of the day next week brings a different mix, and recent Meloday songs sit out for a while.
- Meloday names don't repeat the last two weeks of names, never echo the genre ("Funky Funk") or clash with the time of day, and skip the gloomy, crude or unkind words. A decade only names the mix when most of it comes from then, with nicknames like Cassette, Dial-Up and Ringtone. "Words titles never use" now covers Meloday's own titles as well as AI ones.
- Lyric Glow and Lyric Video sit on a smoother, richer flow of the artwork's colours.
- Light Wall takes its colours from the artwork, and each column rises and falls with its part of the sound.
- M-Wave, Ribbons and Retrowave are gone. If you had one picked, the visualizer is switched off.
- The Ko-fi link is now ko-fi.com/melodaymusic.
- Pages that take their colour from the artwork use a calmer, deeper shade of it, so bright covers no longer glare.
- A detail page's header stays compact as you scroll back up and grows again only when you reach the top.

Fixed
- Since December 2026 Last.fm shares its charts only with Last.fm Pro subscribers. When your API key isn't on Pro, Charts, Trending Artists, the Last.fm Top 100 and Pulse's Last.fm Chart programs are tucked away instead of failing, and Settings says why. Scrobbling isn't affected. The key is checked again every day, so the charts come back on their own if it gets Pro.
- The Last.fm Top 100 playlist on Plex says it no longer updates when the charts need Pro, and Settings can remove it from Plex.
- Adding a Last.fm API key works again.
- When a chart can't load, the message names the service that let it down. Plex hiccups no longer read as Last.fm being down.
- If your Meloday playlist is deleted on Plex while Keep on Plex is on, Meloday Music makes a new one within about 10 minutes, or straight away when you turn Keep on Plex off and on again. Before, it showed an error and stopped updating. Mixes and Essentials kept on Plex come back within the hour too.
- Keeping a mix or Essentials on Plex no longer shows "Something went wrong" after the playlist is made.
- The icon-only sidebar in a narrow window no longer cuts its icons and highlight off on the right.
- Artwork on detail pages has its shadow rounded to match, so no square corners show under the cover.
- Artist pages show an artist's Essentials once, even when there's a playlist of the same name on Plex. Playlists and mixes Meloday keeps on Plex don't show up a second time there or in Jump Back In.
- Artist pages fill Top Songs to 10 when the artist has enough songs.
- The Top Songs list fills its card next to Latest Release.

## 0.99.0

New
- Search knows a lot more ways to describe a sound: 187 of them, up from 112, from shoegaze and drill to the 80s, bass-heavy and cozy, plus over 1,300 everyday words and phrases that lead to them, like "bangers", "3am" and "slow jams".
- Describe something Meloday has no word for, like "sea shanty" or "fireworks", and Sounds Like still finds songs that fit.

Changed
- Search understands "not", "no" and "without", so "chill, not sad" and "no vocals" do what you'd expect. It also takes "chilling", "rainy days" and "café" the way you meant them.
- Sounds Like search is about three times faster.
- The app is about 140 MB bigger, for the model that reads words outside Meloday's vocabulary.

## 0.98.0

New
- Sonic order: sort a playlist so each song leads into the next by tempo, key and energy. It shows up in the sort menu once Meloday has analysed most of the playlist.
- Play and Shuffle on a playlist follow the sort or search you have on screen.
- Four new visualizers: Ribbons, Light Wall, Bloom and Retrowave.
- Make Pulse's daily lineup your own: move its programs, change their days or take them out.
- Move a genre, style or mood into another family from its right-click menu.

Changed
- A fresh look: DM Sans throughout, one consistent style for fields and menus, and a neutral colour scheme that takes its accent from the artwork.
- Mix, station and playlist covers have a new layout, with the name bottom left and the label top right.
- Playlists Meloday keeps on Plex (your Meloday, Made by Meloday, the Last.fm chart) appear once, as Meloday's own pages.
- Artist pages switch sections with filled tabs.
- The genre Essentials covers are compressed by 33%, so the app is about 3 MB lighter with no visible change.

Fixed
- Meloday stays connected to your server when Windows reports a network change. If the server does stop answering, your library stays open and Meloday keeps trying until it's back.
- If the app can't start, it now says why and points to its log folder.
- Screen readers announce icon buttons by name, and song mute is named apart from volume mute.

## 0.97.0

First public release.
