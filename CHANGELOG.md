# Changelog

## Unreleased

New
- Three new weekly playlists of 30 songs on Made for You, under Your Week. My Obsessions has the songs you can't stop playing, and a song stays only if you keep playing it. My Echo Chamber brings back old favourites you haven't heard in a while, each resting eight weeks between turns. My Discoveries has songs from your library you've never played, mostly by artists new to you, and all 30 change every week.
- Plays from Meloday, mixes, radio and Made by Meloday playlists don't count toward My Obsessions. Plays in other Plex apps do.
- When there isn't enough listening to fill a list by its usual rules, its description says which rule gave a little. Each description also names the artist on the cover and the day the list was made.
- Home has a slow glow at the top in the colours of the current Meloday cover, drifting with the page as you scroll.
- Trends has 39 stickers to collect, up from 11 listening traits. Each is one thing you did, from Night Owl and Hot Streak to Rabbit Hole, Countdown, Crate Digger and Deck the Halls. Each has its own colours and shape, on crinkly vinyl with a white border.
- A sticker is yours to keep once you earn it, dated the moment you did it. Ones you haven't earned show how close you've come, like "Your best night so far: 7 of 10 songs".
- Trends has a Stickers tab listing every sticker, grouped by what it says about your listening, and new ones have a dot the first time you see them.
- Pick a sticker to see what you did and the songs, albums or artists behind it, with Play These Songs.
- The Sticker Album tab lays the stickers you've earned out on a soft, grainy page in Meloday colours. Hover over one to see what it is, drag them anywhere, and Tidy Up puts them back. Your layout is kept.
- You also collect holographic stickers: your most-played album of every month and artist of every year, on their covers and photos. Move the pointer over one and the foil shifts colour.
- Release years, genres, countries and live, remix, acoustic and instrumental versions for the stickers come from your Plex library, read in the background the first time you open Trends.
- Artist, tag and built mixes, radio stations and artist Essentials can be kept on Plex too. Choose Keep on Plex from a mix's menu, or the button on an Essentials page, and it becomes a Plex playlist that other Plex apps can play. Mixes get a fresh run of songs every day. Each one goes over with its Meloday cover.
- Meloday Music now notes the songs you skip and the ones you hear through, for the Channel Surfer and Faithful Listener stickers. Skips don't count as plays anywhere else.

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
- Keeping a mix or Essentials on Plex no longer shows "Something went wrong" after the playlist is made.
- The icon-only sidebar in a narrow window no longer cuts its icons and highlight off on the right.
- Artwork on detail pages has its shadow rounded to match, so no square corners show under the cover.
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
