# Cinedex help

## Welcome
Cinedex catalogs your video library: films and series on hard drives and USB drives, DVDs, Blu-rays and other media. It fetches entries from TMDb (summary, poster, cast, genres), reads the technical details of your files with MediaInfo, and keeps track of what you have watched and lent.

To get started:
- **Settings > Metadata**: paste your TMDb token (free on themoviedb.org, Settings > API > "API Read Access Token").
- **Add from disk** (Ctrl+H): choose a folder of films, or individual files, then **Scan** and **Import the selection**.
- Unambiguous films are linked to TMDb; for the others, the **To review** window shows you the candidates at the end.

This help opens with **F1** or the **Help** link at the bottom of the left sidebar. The search box at the top filters the topics.

## Adding films from a disk
**Add from disk** (Ctrl+H) opens the import window.
- **Browse...** then **Scan**: looks for videos in a folder (and its subfolders).
- **Choose files…**: adds one or more specific files. You can also drag files or folders into the window.
- Uncheck the files to skip, then **Import the selection**.

Import options:
- **Identify with TMDb during import**: looks up each film's entry. Otherwise films are added with their title only, and you can run "Update from TMDb" later.
- **Use the nfo file if there is one** (checked by default): title, year and TMDb or IMDb IDs are read from the .nfo file next to the video; unchecked, only the file and folder names count.
- **Technical info (MediaInfo)**: reads codecs, resolution, runtime, audio tracks and subtitles.
- **Ignore ( ) and [ ] in names**: "17 fois Cécile Cassard (Christophe Honoré - 2002).mp4" gives the title "17 fois Cécile Cassard"; the year in brackets is still read.
- Release terms (1080p, x265, TrueHD, VOSTFR, etc.) are removed from titles. The list can be edited in **Settings > Import and scan**.

Files already in the catalog are never imported twice. Samples and trailers (files that are too small, or named sample, trailer…) are skipped.

### Watched folders
A folder scanned with **Watch this folder** ticked becomes a watched folder. In **Settings > Import and scan**, tick **Offer new files as soon as they arrive in the watched folders** (off by default); each folder can then be unticked.
- About ten seconds after a video has finished copying into a watched folder, a "N new file(s) to import" button appears at the bottom of the left panel. It opens the import window with those files: tick the ones to add, then **Import the selection**.
- Cinedex only offers: it imports, renames, moves and deletes nothing on its own. A file offered and then left aside does not come back; a file already in the catalog is never offered.
- Same rules as a scan: extensions, minimum size and ignored words from the settings.
- An unplugged disk or a switched-off network share is looked for every minute. When it returns, the videos that arrived while it was away are offered. On a network share, Windows change notices are sometimes lost: if a file is missing, scan the folder.

## USB drives and MediaID
Each file keeps its **MediaID**: the name of the drive it was found on (the name shown in "Properties" in Windows).
- Give each USB drive a distinct name: Cinedex then recognizes it even if its drive letter changes (E:, F:…).
- Two different drives may hold a file at the same path: they are not mixed up.
- If you play a film whose drive is unplugged, Cinedex tells you which drive to plug in.
- Next to the **Play** button (right panel and full record), a **badge** tells whether the file is there: **Available** (green), **Missing – plug in “MediaID”** (red), or **Checking…** while it is tested. The drive is checked live, without freezing the window; a network drive that does not answer within 2 seconds shows **Missing (timed out)**. For a film in several parts, one is enough to be “Available”; the tooltip lists each file. The result is saved: the **Missing files** filter and the “(not found)” of the technical info follow it. A title without a file (wish list) has no badge.
- The MediaID can be edited in the film's details, **File** tab, and searched with advanced search.

## TMDb entries and "To review"
Cinedex links each title to its TMDb entry:
- If the .nfo or the file name contains a TMDb or IMDb ID (tt…), the right entry is taken directly. These films are processed first.
- Otherwise Cinedex searches by title and year: a single result within one year is linked automatically.
- In every other case (several results, none with the right year, no year), Cinedex does not guess: the title goes to **To review**.

The **To review** window opens by itself at the end of an import or update, and stays available from the "To review (N)" entry in the left sidebar. For each title:
- **Choose** under the right candidate (poster, year, original title, summary);
- **See on TMDb ↗** opens a candidate in the browser, **See all suggestions on TMDb ↗** opens the whole search;
- **Other search…** to search by original title or IMDb ID;
- **None of these**: the title stays in the catalog without an entry.

For a single title: **Link or update from TMDb** (Ctrl+U). For several titles: **Update from TMDb** (Ctrl+Shift+U) on the selection or on all displayed titles. An update completes existing entries and never creates duplicates. A **locked** title is never changed from the Internet.

**Your corrections are protected field by field.** When you edit the title (or the original title), the synopsis (or the tagline), the poster or the genres in the card, the matching box under **Locked** (Status tab) ticks itself: later updates (TMDb, .nfo) keep that field as it is and complete the rest (runtime, ratings, cast…). Untick the box to let the field follow TMDb again. The poster lock is saved as soon as you change the poster; the others with the card.

## IMDb, Rotten Tomatoes and Metacritic ratings
- **TMDb**: rating provided with the entry.
- **IMDb**: read from IMDb's official public file (downloaded at most once a day) and, if you have a key, through OMDb.
- **Rotten Tomatoes** and **Metacritic**: through OMDb. Create a free key on omdbapi.com and paste it in **Settings > Metadata**.

If an API reaches its limit during an import, Cinedex offers to finish without it or to stop.

## A film's details
A click on a title shows its details in the right panel, whose width you set by dragging the handle between it and the list; a double-click (or Alt+E) opens the full, editable entry with its tabs:
- At the top of the full record, the **Play** button (Ctrl+P) starts the film like the one in the right panel (drive to plug in, other drive letters, external player, viewing history), with the presence badge next to it.
- **Details**: titles, year, runtime, summary, countries, studio, IMDb ID, trailer. The **TMDb number** also accepts `tv/322888` for TV movies, which TMDb files under its television section, and the address of a TMDb page pasted from the browser.
- **You will also like**: below the cast, Cinedex suggests films from **your** catalog that are close to the one shown, with the reason for each (same saga, same director, shared keywords or genres). Everything is computed from the database, so it is offline and instant; only films you own are suggested.
- **TMDb suggestions**: a button asks TMDb what viewers of this film also liked. One call per title, the result is kept. Suggestions already in the catalog are ticked and open with a click; the others are added to your wishlist.
- The **trailer** button in the right panel opens the video in your browser. TMDb fetches it with the rest of the record; **Settings > Metadata** offers to fill in the missing ones in one pass.
- **Ratings**: your rating and the TMDb, IMDb, Rotten Tomatoes and Metacritic ratings.
- **Cast**: actors with their photo and role; a click opens the actor's page. The crew (directing, screenplay, music) follows.
- **File**: full location, MediaID, size, runtime, container, video and audio codecs, languages, subtitles. **Reread technical info** runs MediaInfo again. **Add a part** attaches a CD2, part2… to the same film.
- **Copy**: medium, case, version, location, price, and full **loan** management (lend, return, history).
- **Genres**, **Organization** (collection, tags, groups) and **Status** (watched, favorite, owned, locked, adult content, comments), with the **viewing history**: every time you watched the film, at its date.

Runtimes are shown in hours and minutes.

## Actors
The actors of each TMDb entry are kept (the number can be set in **Settings > Metadata**). The **Actors** link in the left sidebar replaces the posters in the central area with everyone in the catalog (photo, name, number of titles), with a search box at the top; clicking a **Library** filter (All titles, Movies, Series…) or **Posters** brings the posters back. Clicking a person shows their photo, biography and catalog films in the right panel (clicking a film goes back to the posters on that film); a double-click opens their full page; an actor's page shows the biography, TMDb and IMDb links, and all their films in the catalog.

## Directors
Directors have their own page, like actors. In a film's details (**Cast** tab) and in the right panel, the **Directing** section shows them with their photo: a click opens their page (biography, dates, place of birth, TMDb and IMDb links, downloaded from TMDb the first time) and the list of **all the films they directed** in the catalog; clicking a film shows it in the list.

The **Directors** link in the left sidebar shows the catalog's directors in the central area, in place of the posters, sorted by number of films; the **Library** filters bring the posters back. **Download missing records** fetches the biography and photo of those who don't have them yet in one go. The link is shown or hidden in **Settings > Left sidebar**.

## Collections
A **collection** groups the films of a saga or box set (Back to the Future, The Lord of the Rings…). It is created when a film linked to TMDb that belongs to a saga is imported, or by hand in the **Organization** tab of the details.

The **Collections** link in the left sidebar shows, in the centre of the window, a gallery of cards: one per collection, with its backdrop and its count of films. A click on a card shows its films in the list; the **‹ Collections** button above the list (or **Alt+Left**) returns to the gallery. Genres have the same gallery: expand **Genres** in the sidebar.

**Manage collections…**, in the gallery, and **Collection details…**, when you are inside one, open the collections window, each with its backdrop, poster, overview and every film of the saga in release order:
- films **in the catalog** carry a check mark; a click shows the film in the main list;
- **missing** films are dimmed with their TMDb poster; a click opens their TMDb page.

**Only incomplete collections** keeps the sagas that are missing films. **Refresh from TMDb** reloads the chosen collection, **Rename…** changes its name and **Delete the collection…** removes it (its films stay in the catalog). **Complete all from TMDb** finds by name the collections created by hand or brought over from EMDB, then downloads the missing records and backdrops.

Collection management is turned on or off in **Settings > General** (on by default). When it is off, the link disappears from the sidebar and collection records are no longer downloaded during imports.

## Series
A series linked to TMDb gets its seasons and episodes. The **Seasons and episodes** button on the details attaches the files from a folder (names S01E02 or 1x02), marks episodes as watched and plays them.

**Series tracker** (left sidebar link, with the number of series that have episodes to watch) shows for each series its progress (episodes watched out of episodes aired), the **next episode to watch** — the **Seen** button marks it and moves to the next one — and the **next announced airing**. On the right, the calendar of episodes announced for the next 60 days. **Refresh from TMDb** fetches new episodes and dates for airing series. Double-clicking a series shows it in the catalog.

## Right-click on a film
A right-click in the list or on a poster opens a menu acting on **the whole selection**: open the details, play, open the folder, watched / not watched, favorite, batch edit, update from TMDb, update the .nfo files, re-read the technical info, clear the record, merge the selected films, delete. A right-click on a film outside the selection selects it first; on a film already selected, the batch is kept.

**Merge the selected films** gathers records you name yourself, without Cinedex checking that this is the same film: that is for you to know. The kept record takes over every video file of the others, nothing is erased on the disk, and the database is backed up first. For the duplicates Cinedex can recognize, use **Duplicates** in the left sidebar instead.

## Search and sort
- The **Search…** box (Ctrl+F) searches titles (title, original title, alternative title), summaries and cast and crew names, ignoring capitals and accents ("penelope" finds "Penélope Cruz"; in names, accents are ignored once 3 letters are typed). A single letter searches titles only: names join in from 2 letters. While searching, the list is sorted by **Relevance**: first the film whose title is exactly the one searched, then those whose title starts with it, those whose original or alternative title starts with it, those whose titles contain every word, then those found by their summary, and last by their cast. Another sort can be chosen during the search; otherwise the previous sort comes back when the search is cleared.
- Sorting by **Title** ignores the leading article ("The", "Le"…), accents and capitals, and compares numbers by their value: "Rocky 2" comes before "Rocky 10", "300" before "2046".
- **Sort by** orders the list; the button next to it reverses the order. The **IMDb**, **TMDb**, **Metacritic** and **Rotten Tomatoes** ratings sort from best to worst; films without a rating stay at the end of the list in both directions.
- **List** (Ctrl+1) or **Posters** (Ctrl+2) changes the layout.
- **Esc** clears the search, the filter and the criteria.

**Advanced search** (Ctrl+Shift+F, or the link in the left sidebar) combines conditions on every field: genre, ratings, year, runtime, actor, director, MediaID, codec, audio tracks, loan, watched… Conditions are combined with AND or OR, and the number of matching films is shown as you type.

Example: Genre is Comedy, then IMDb rating > 7, then Year ≥ 2000.

**Tooltips**: turn on "Tooltip when hovering over a film" in **Settings > General** to show, when hovering over a film in the list or the posters, its title, genres, IMDb rating and the beginning of its synopsis. They are off by default.

## The left sidebar
- **Home**: the page that answers "what do I watch tonight". It offers films never watched, well rated and playable right now (the disk is plugged in), sagas whose first film you watched but not the next one, the latest additions, and films owned for more than six months and never watched. The draw changes once a day. Clicking a film opens its full record, and the list behind it moves to that film. The button also opens the Netflix-style web view in the browser (see “Netflix-style web view”).
- **Library**: quick views (watched, favorites, shortlist, lent, video files…).
- **Duplicates (n)**: films present more than once in the catalog (same TMDb record or same IMDb ID; failing any identifier, same title and same year). One click shows them in the central area, group by group, as a list or as posters: each group says why its records were matched and has its own **Merge this group…** button; at the top, **Search again** and **Merge all groups…**. Clicking a record opens it, and Previous / Next step through its group so you can compare. The kept record gathers every video file of the others, the database is backed up before each merge, and no file on the disk is touched.
- **Definition**: submenu Standard definition, High definition, Ultra HD (4K), 3D.
- **Lists**: the reference lists (the IMDb Top 250, and your own). Choosing a list shows the catalog's films that belong to it, and a banner says how many are missing, with a way to add them all to the wishlist at once.
- **My lists**: your personal groups ("Family night", "To rewatch"), entered in the Organization tab of the details or through a bulk edit. They are **ordered**: opening a list shows it in your order, and two toolbar buttons move the selection up or down. A title added goes to the end. Choosing another sort (title, year…) wins for as long as you keep it.
- **Browse**: submenus **Genres**, **Decades**, **Countries** and **Languages**. Each lists only what the catalog actually holds, so a click never lands on an empty view. One submenu acts at a time: choosing a genre releases the country, and going back to a library view releases everything.
- At the top, the **Library**: All titles, Watched, Not watched yet, Favorites, Shortlist, Movies only, Series only, Lent, Video files, **Films without info** (titles never updated from TMDb) and the Definition submenu.
- At the bottom: **To review**, **Advanced search**, **Actors**, **Directors**, **Series tracker**, **Collections**, **Appearance**, **Settings** and **Help**.

The views and links shown are chosen in **Settings > Left sidebar**.

## Loans
In the right panel or the **Copy** tab of the details: enter the borrower (names already used are suggested) and the date, then **Lend**. **Mark as returned** closes the loan. The history keeps every loan of the title; a wrong line can be deleted. The **Lent** view in the sidebar lists the titles that are out.

## .nfo files
Cinedex reads and writes .nfo files in Kodi format (Settings > .nfo files):
- on import, a .nfo next to the film completes its entry, and its IDs are used to find the right TMDb entry;
- after a TMDb update, the .nfo can be created or completed, with a .nfo.bak safety copy.

## Appearance, language and window
- **Appearance** (left sidebar) or **Settings > Appearance**: light mode, dark mode or same as the system.
- **Settings > Appearance** also sets the **icon set** (thin line, bold line, two-tone, or classic Buddha), the **menu color** (left sidebar: stone, slate, sage, lavender, dusty rose, white), the **accent color** (velvet red, blue, green, violet, amber, graphite) and the **font** (Inter included with Cinedex, system font, Segoe UI, Calibri, Verdana, Trebuchet MS, Georgia, Arial). Each swatch shows the color in light and dark theme; everything applies when saved, without restarting.
- **Interface language**: French, English, Chinese, Hindi, Spanish, Arabic, Portuguese, Russian, German, Japanese. It applies on restart, which is offered right away.
- **Window at startup**: maximized (default), full screen, or the size from last time. **F11** toggles full screen.
- The language of TMDb summaries and genres is set separately (Settings > Metadata, fr-FR by default).

## Catalogs
Several independent catalogs can coexist (for example: films, series, a relative's collection). The menu under the logo opens, creates, renames or removes them. A removed catalog is moved to the backups, never erased. While an operation is running (TMDb update, import, export, backup), opening or creating another catalog is refused: wait for it to finish.

**Renaming a catalog**, including the open one: in the catalogs window, choose it in the list (the open catalog is chosen at first), type the new name in the field, then click **Rename**. **Settings > Maintenance > Rename the catalog…** does the same. What follows the name:
- the catalog folder, with its database, images and settings; the open catalog is closed and reopened under its new name, and the web showcase is restarted if it was running;
- the catalog opened at next startup;
- the catalog's .zip backups (`cinedex-<name>-<date>.zip`), renamed so they stay in the restore list and in the number of backups kept;
- a copy of the database is made first, in the backups (`…-avant-renommage-<old name>.db`), and the activity log records the old and new names.
Changing only the capitals is allowed. Renaming is refused, with a message, if the name is missing, is already the catalog's name or belongs to another catalog, or if an operation is running. If another program holds a file of the catalog (another Cinedex window, File Explorer open in its folder, an antivirus), Cinedex retries for a few seconds, then says what is blocking; the catalog then keeps its name.

## Settings
- **General**: language, window at startup, adult content, tooltips, collections, data folder, activity log.
- **Appearance**: theme, icon set, menu color, accent color, font.
- **Film list**: columns shown in the list view (poster, year, "Series" label, medium, runtime, genres, IMDb rating, my rating, loan, favorite, watched, number). Genres and IMDb rating are hidden by default.
- **Backups** and **Export**: see below.
- **Network**: proxy for Internet access (see below).
- **Screen saver**: on or off, idle time, slideshow interval, titles under the posters.
- **Left sidebar**: views and links shown.
- **Import and scan**: video extensions, minimum size, words that make a file ignored, subfolders, terms removed from titles, options checked by default.
- **Metadata**: TMDb token, language and country, number of actors, OMDb key, IMDb file; a button updates via TMDb only the titles without a TMDb entry (never imported).
- **.nfo files** and **Playback and tools** (MediaInfo, external player, mark as watched on playback).
- **Maintenance**: upkeep of the open catalog's database (see below).
- **Statistics**: figures for the open catalog (films, series, episodes, actors, directors, watched, favorites, lent, files, file size, total film runtime, titles linked to TMDb, to review) and breakdowns by genre, decade, definition, medium and drive (MediaID).

## Screen saver
When the Cinedex window is active but neither the keyboard nor the mouse has been used for **5 minutes**, a full-screen slideshow of the catalog's posters starts: each poster is shown over the film's blurred backdrop, with its title and year, then fades into the next one. Posters play in random order, each once before starting again.

Any key, click, wheel turn or mouse movement closes the slideshow. It does not start when Cinedex is not in the foreground (for example while a film plays in another program) or when no film has a poster; titles marked as adult content are left out when they are hidden in the list.

Everything is set in **Settings > Screen saver**: on or off, idle time (1 to 240 minutes), interval between posters (2 to 300 seconds) and the title under the posters.

## Database maintenance
The **Settings > Maintenance** tab shows the location, size and contents of the open catalog's database, and offers:
- **Rename the catalog…**: the open catalog gets a new name, along with its .zip backups (see Catalogs); Settings close and it reopens right away.
- **Back up now** and **Open the backups folder**.
- **Purge the catalog**: deletes all the content of the open catalog (titles, copies, files, people, collections, loans, series, images). Its settings, reference lists, custom fields, saved filters and scan folders are kept. Two confirmations are asked; the database is backed up just before (backups folder), but images are not.
- **Remove unused actors**: people who no longer appear in any credits (the number is shown on the button).
- **Merge duplicate actors and directors**: records with the same name (ignoring accents and capitals) are grouped; two namesakes with different TMDb or IMDb records stay separate.
- **Manage duplicate films**: closes the settings and opens the **Duplicates** view of the main window, the only place where they are handled (see "The left sidebar").
- **Renumber the films in the current sort order**: copies (No. column) are numbered from 1 to n in the sort order of the main list (for example Title ↑ or Date added ↓).
- **Delete empty collections, tags and groups** and **Clean up unused images** (posters, backdrops and photos nothing uses any more).
- **Check database integrity** and **Compact and optimize the database**.

These operations apply immediately, without “Save”. Each one that changes the database asks for confirmation and first makes a backup in the backups folder.

## Checking video integrity
The **… > Check video integrity…** menu finds empty, truncated or unreadable files, for example before giving a disk away. **Read-only**: no file is modified, moved, repaired or deleted.
- **Quick check** (MediaInfo, included with Cinedex): a few tenths of a second per file. It sees a file that is **empty**, **truncated** (shorter than its own header says: interrupted copy, full disk) or **unrecognizable**. It does **not** see a damaged picture in the middle of the film.
- **Full check** (checkbox): decodes the whole file and also sees damaged pictures. It needs **ffmpeg** or **ffprobe** installed on the computer; Cinedex does not provide them. ffmpeg is looked for next to ffprobe (Settings > Playback and tools), in Cinedex's `tools\ffmpeg` folder, then in the PATH. Very long: roughly the length of the films divided by the speed of the computer.
- One file at a time, at low priority so as not to load the disk. **Stop** keeps what is done; running it again does not recheck files unchanged since (same size, same date).
- An unplugged disk or an absent network share is noticed once: its files are counted "absent" and are not marked damaged. A locked file is taken up again at the next check.
- With several titles selected, the check can be limited to them. Double-click a row to show the title in the catalog; **Show these titles in the catalog** opens the "Damaged files" view.

## Files to replace
The **… > Files to replace…** menu ranks the titles whose file deserves a better version. It is a report only: no file is deleted, moved or replaced.
- Each defect adds its points to the score (100 at most): standard definition (under 700 lines), 720p, no audio track in the chosen language (or unknown language), no subtitles, old codec (MPEG-1/2, DivX, Xvid, WMV, VC-1, RealVideo…). The points of each defect and the expected language are set at the top of the window; they are kept in the catalog. **Default weights** restores them.
- A title with several files is judged on its best one. The list is sorted from the highest score down; **Only titles with defects** hides those at 0.
- Titles none of whose files MediaInfo has read yet are listed apart, without a score: right-click > **Reread technical info (MediaInfo)** reads them.
- **Export as CSV…** saves the displayed report (Excel, LibreOffice). Double-clicking a title closes the report and shows it in the catalog.

## Sync watched films with Jellyfin
The **… > Sync watched films with Jellyfin…** menu adds the films watched on a Jellyfin or Emby server (the living room, the TV) to Cinedex's viewings.
- **Off by default**: nothing is called on the network until **Enable sync with Jellyfin** is ticked.
- **One way only**: from the server to Cinedex. Nothing is ever written to the server (Cinedex only sends reads).
- **Conflict rule**: Cinedex only adds. A dated viewing is added unless the film already has one on the same day; a film watched without a date only if it has no viewing yet. A film "unwatched" on the server stays watched in Cinedex; no viewing is removed or changed. Two syncs in a row therefore give the same result.
- **API key**: created in Jellyfin (Dashboard > API Keys), it is kept in the system vault (Windows Credential Manager, macOS keychain, libsecret), never in the database, the log or a backup. **Forget the key** removes it. The address, the account and the paths are catalog settings.
- **HTTP address**: a warning is shown if the address leaves this computer without HTTPS, because the key then travels unencrypted over the network.
- **Preview**: reads the account's watched films and shows what would be added, what is already in Cinedex and what was not matched, without writing anything. **Add N viewing(s)** writes exactly that preview; changing a setting clears it.
- **Matching**: TMDb ID, then IMDb, then file path, file name, and finally title and year. If the server sees the films under another path (for example `/media/films` while here it is `\\NAS\films`), enter both path beginnings. When several films are possible, the viewing is flagged under **Not matched**, never assigned at random.
- Only films are read (not series episodes), with their last played date.

## Importing Letterboxd history
The **… > Import Letterboxd history…** menu brings in years of viewings and ratings from Letterboxd.
1. On letterboxd.com: **Settings > Data > Export your data** downloads a .zip archive.
2. In Cinedex, **Choose the export…**: the archive, or one of its files diary.csv, watched.csv, ratings.csv.
3. Check the preview, then **Add**. Nothing is written before that.
- **What is brought in**: the diary (diary.csv, one dated viewing per line, rewatches included), films seen without a date (watched.csv) and ratings (ratings.csv): 0.5 to 5 stars become 1 to 10 in **My rating**.
- **Matching**: by title or original title, and year. Letterboxd titles are often in English or in the original language: a film for which the catalog has neither is not recognized. If several films in the catalog match, the line is flagged, never assigned at random.
- **Cinedex only adds**: a viewing already there on the same day is not doubled, an undated "seen" is added only to a film with no viewing, and a rating only fills an empty **My rating** (a different rating is kept and flagged). Importing the same file twice adds nothing.
- **Not matched**: the list says why for each film. **Copy the report** or **Save the report…** to keep it.
- The import can be undone with **Ctrl+Z** like a bulk operation.

## Undoing a bulk operation
**Ctrl+Z** (outside a text field, where it undoes typing) or the **… > Undo: …** menu undoes the last bulk operation: deletion, watched / unwatched, favorites, owned / wish list, adding to a list, bulk edit, TMDb update. A confirmation first says what comes back and what does not.
- **What comes back**: in the database, the affected titles return exactly to their previous state — record, genres, tags, lists, copies, files and tracks, viewings, loans, credits, seasons, image links. A tag, list, person or image the operation had added and that nothing uses any more is removed too.
- **What does not come back**: video files moved or renamed, NFO files written, downloaded image files. File renaming, renumbering and merging duplicates do not go through undo; the last two make a backup before starting.
- **Refusal**: if one of the titles was changed since (an edited record, another operation), the undo is refused with the list of titles concerned and nothing is changed. The same if a linked person or image was deleted since.
- The last 10 operations are kept in the catalog (64 MB at most) and are undone from the newest to the oldest. Beyond 5,000 titles, Cinedex warns before starting that the operation cannot be undone, and you can give up. The gift disk does not take this history.

## Keyboard shortcuts
- **F1**: help
- **Ctrl+F**: search; **Ctrl+Shift+F**: advanced search; **Esc**: show all
- **Ctrl+H**: add from disk; **Alt+A**: add a title; **Ctrl+T**: search TMDb
- **Ctrl+U**: link or update from TMDb; **Ctrl+Shift+U**: update from TMDb
- **F2**, **Alt+E** or double-click: edit the entry; **Del**: delete from the catalog
- In the record: **Ctrl+Page Down** / **Alt+→** and **Ctrl+Page Up** / **Alt+←** save and move to the neighbouring title of the view the record was opened from
- **Ctrl+P**: play (also in the full record); **Ctrl+O**: open the file's folder; **Ctrl+I**: reread the technical info
- **Ctrl+M**: merge the selection; **Ctrl+Shift+C**: copy the paths; **Ctrl+E**: export the selection; **Ctrl+L**: add to the last list used
- **Ctrl+Z** (outside a text field): undo the last bulk operation
- **Ctrl+S**: watched / not watched; **Ctrl+D**: favorite; **Ctrl+R** or **F7**: a random unwatched title
- **Ctrl+1**: list; **Ctrl+2**: posters; **F5**: refresh; **F11**: full screen
- **F8**: shrink the sidebar to its icons or expand it; **F9**: fold or reopen the right-hand record
- In the poster view: **arrows** to move (with **Shift** to extend the selection), **Home**/**End**, **Page Up**/**Page Down**, **Enter** to open the details, **Ctrl+A** to select all, **Ctrl+click** and **Shift+click** for multiple selection.

## Accessibility
Every button is announced by name to screen readers (Narrator, NVDA, VoiceOver), including icon-only buttons; posters in the grid are announced with their title and year. Text colors meet the recommended contrast (WCAG AA) in light and dark theme, whatever the accent or menu color. All main navigation works from the keyboard (see shortcuts).

## Large catalogs
Cinedex is built for catalogs of more than 10,000 films: only the visible rows and posters are created, posters are decoded in the background, and marking a film watched or favorite updates only its row. The list and the Home statistics are read in the background: the window opens and stays usable meanwhile (“Loading the catalog…”), including after an action on hundreds of films. Performance is checked with every version on a 12,000-film catalog.

## Installation and updates
**Cinedex-win-Setup.exe** installs Cinedex for the user (no administrator rights) with a shortcut on the desktop and in the Start menu. The installed version checks at startup whether a new version is published: an **Update available** button then appears in the left sidebar; it installs in a few seconds (only changed files are downloaded) and Cinedex restarts on it. **Settings > General > Updates** lets you check on demand or turn off the check at startup. Catalogs and settings are never touched by an update. The portable version (.zip archive) is still available and is updated by hand; Linux (AppImage) and macOS (.pkg) have their own installer too.

**Linux, portable archive** (`Cinedex-…-linux-x64.tar.gz`, which keeps execute permissions): extract it wherever you like, for example `sudo tar -xzf Cinedex-…-linux-x64.tar.gz -C /opt` (folder `/opt/cinedex`), then run `bash /opt/cinedex/install.sh`: Cinedex shows up in your applications with its icon, dock included (right-click > **Pin to Dash**). With `sudo` the launcher is installed for all users; `install.sh --uninstall` removes it. Run Cinedex as a normal user, never as root.

## Backups
**Settings > Backups** makes complete backups of the open catalog: a .zip archive containing, as chosen, the **database** (records, ratings, loans, files, catalog settings), the **images** (posters, backdrops, photos) and the **shared preferences** (appearance, language, window, log), with a manifest.
- **Back up now** makes a backup right away.
- **Automatic backup**: never, at every start, once a day, a week or a month. It runs in the background while Cinedex is open.
- **Folder**: by default the "dumps" subfolder of Cinedex's backups; **Choose…** allows a USB drive or a synced folder, for example.
- **Backups kept**: beyond this number the oldest are deleted (0: all kept).
- **Restore…** replaces the catalog database with the chosen backup's (a copy of the current one is kept first) and adds missing images; Settings close and the catalog reopens. The backup is checked before anything is touched: an archive that is damaged, comes from a newer Cinedex or is too large for the free space is refused with the reason on screen, and the catalog stays as it was. Restoring waits for a running operation to finish.

## Cinedex on Android
The Android app (an .apk file, installed by hand, outside the Play Store) lets you browse the catalog on a phone, read-only: search, list with posters and genres, and each film's details (overview, ratings, director, cast).
1. On the computer, create a backup with the database and the images (**Settings > Backups**).
2. Copy the .zip file to the phone (USB cable, cloud, e-mail…).
3. In Cinedex on the phone, tap **Import a backup** and pick that file. A new import replaces the phone's catalog. The backup is checked as for a restore (sound database, known version, free space): if it is refused, the phone's catalog does not change.

**"Do I already have it?"** In a shop or at a flea market, tap **Scan a code**: the phone's camera opens; photograph the barcode of the box (EAN-13, EAN-8, UPC). If a copy in the catalog carries that code, its details open; otherwise Cinedex answers "not in the catalog". Typing the digits of the code in the search gives the same answer.
- Offline: the photo is read on the phone and then deleted; nothing is sent. Cinedex has no access to the camera and does not ask for the permission: the phone's camera app takes the photo.
- Only copies whose code was entered are found (**EAN / UPC** field of the Copy tab, on the computer). A code entered with spaces, dashes or as a 12-digit UPC is recognized.

**Refresh from the computer**, without a cable, on the same Wi-Fi:
1. On the computer, open the **Netflix-style web view**, tick **Local network** then **The phone can download the latest backup**, and **Start**. The window shows which backup will be sent: the most recent one that contains the database (Settings > Backups); create one just before to send the current state.
2. On the phone, tap **Refresh from the computer**. The first time, type the address and PIN shown by the computer, or tap **Photograph the QR code**. After that, one tap is enough as long as the web view has not been restarted.
- An interrupted download (Wi-Fi dropping) resumes where it stopped on the next try. A backup already imported is not downloaded again.
- The received backup is checked as for a restore (sound database, known version, free space); if it is refused, the phone's catalog does not change.
- Security: the box is unticked by default and only works with the local network. The backup contains the **whole** catalog (ratings, loans, file locations…), not just what the page shows, and it travels **unencrypted** over the Wi-Fi: it is served only to a device signed in with the PIN or the QR code, read-only, and the phone only talks to a local network address. For this the app asks for the Android "Internet access" permission, used only to reach the computer.

To install the APK, allow installing apps from unknown sources in the Android settings.

## Gift drive
To give films with their records: copy the films yourself to a USB drive (exFAT, with a name such as "NOEL2026"), create a catalog with that name, import the drive and complete the records. Then, in the toolbar's **…** menu, **Export to a gift drive…**:
- only drives plugged in through USB are offered (keys and external hard drives; never the partitions of the computer's own disk). A sleeping drive shows as "not ready": open it once in Explorer, then **Refresh**;
- Cinedex first checks that every file is on that drive (titles elsewhere can be left out of the gift), that there is enough room (counting the drive's allocation unit), and lists the records without information;
- it adds **Cinedex.exe**, **Catalogue.html** (a page that opens in any browser, Mac included) and **LISEZ-MOI.txt** at the root, and a **Cinedex** folder with a copy of the catalog, the posters and VLC. The films are neither copied nor modified;
- the copy holds no loans, viewing history, ratings, favorites, comments, prices or settings of yours, and its paths are relative: the drive works whatever its letter.

Started from the drive, Cinedex opens in **gift mode**: Home, list and posters, records, search and playback with VLC full screen. The recipient can mark films watched, favorite and rate them; import, TMDb, settings and maintenance are absent, and nothing goes through the Internet. Exporting again replaces the gift (after confirmation: what the recipient noted there would be lost). The new gift is prepared next to the old one, which is only removed once the new one is complete: the export therefore needs room for both. **Stop**, in the progress bar, ends the export before the switch, and a failed export leaves the drive as it was.

## Netflix-style web view
To browse the catalog on a TV, tablet or phone, like on a streaming platform: **…** menu of the toolbar > **Netflix-style web view…**, then **Start**.
- Even simpler: the **Home** button of the left pane starts the web view if it is not running and opens it in this computer's browser. For **Home** to show only the window's home page, clear the check box in **Settings > Network**.
- The page shows a large banner (backdrop, overview and trailer, which starts muted after a few seconds), then rows that scroll sideways: Tonight, Recently added, You may also like, Resume a saga, Top rated, the IMDb Top 250, your lists, collections, series and one row per genre. A poster grows on hover; a click opens its card (ratings, director, cast, collection, similar movies). **See all** shows the whole row; **Movies** and **Series** the whole catalog; search ignores accents and case.
- With a keyboard or a TV remote: the arrows move from poster to poster and from row to row, Enter opens, Back or Esc closes.
- **This computer only** (default): the page only listens on 127.0.0.1. **Open in the browser** shows it directly.
- **Local network** (check box, also in Settings > Network): the page becomes reachable from the other devices at home. Scan the **QR code** with the phone or tablet, or type the address and the **6-digit code** on the TV. After 5 wrong codes a device can no longer try; after 30 in all, the code is disabled for everyone (the QR code still works). A browser stays signed in as long as it comes back at least every 12 hours. On Windows, Cinedex offers to add a firewall rule limited to Cinedex.exe, to the chosen port (47800 by default), to **private networks** and to the local subnet; **Remove the firewall rule** removes it.

Security: the link, the QR code and the code change at each start and are never saved; ten wrong codes disable the code. The page is **read-only** (the database is opened read-only), shows neither the wishlist, loans, prices or comments, nor file paths, nor your TMDb and OMDb keys, and loads nothing but the trailer player (youtube-nocookie.com). It only answers private addresses: **never open the port to the Internet** (port forwarding, UPnP). To watch away from home, use a VPN (WireGuard, Tailscale). The connection is plain HTTP, not encrypted: keep the local network option for a trusted Wi-Fi. Closing the window keeps the web view running; quitting Cinedex or switching catalogs stops it. Playing movies in the browser will come in a later version.

## Exporting the list
**Settings > Export** saves the film list as **CSV**, **TSV** or **Excel (.xlsx)**: the displayed list (current search, filter and sort) or the whole catalog, with the checked columns (number, title, original title, year, genres, country, spoken languages, studio, certification, runtime, directors, main actors, IMDb, TMDb, Metacritic and Rotten Tomatoes ratings, your rating, watched, favorite, medium, location, collection, loan, resolution, MediaID, files, size, TMDb and IMDb IDs, date added, synopsis). The CSV uses the system language's separator (";" in French) and opens directly in Excel. In CSV and TSV, a text starting with =, +, - or @ gets an apostrophe in front: a spreadsheet cannot take it for a formula. Columns and format are remembered.

## Proxy
If your network requires a proxy, turn on **Settings > Network > Use a proxy**, choose **HTTP** or **HTTPS** and enter its address as **server:port** (for example myserver.proxy.com:8080). **Test the connection** checks that TMDb answers through this proxy. All of Cinedex's connections (TMDb, OMDb, IMDb ratings, images) then go through it; the change applies when saved, without restarting. When off (the default), Cinedex follows the proxy set in the system.

## Data, backups and security
- Catalogs, images and logs are in the data folder (Settings > General > Open the folder). In portable mode, a portable.flag file next to Cinedex.exe puts the data in a data subfolder.
- A backup of the database is made automatically before each update of its format.
- **Activity log** (Settings > General, on by default): every action taken in Cinedex (add, edit, delete, watched, favorite, loan, import, TMDb update, "To review" choice, playback, catalogs, settings) is recorded with the date, time and catalog, in one file per day (journal-YYYY-MM-DD.log, kept 90 days). **Export today's log…** makes a copy; **Open the logs folder** shows all the files. The log is written in French.
- The TMDb and OMDb keys are stored in the system's secure vault (Windows Credential Manager), never in Cinedex's files.
- Cinedex never changes your video files. Deleting a title from the catalog does not touch the disk.

## What's new
### 0.20.1
- **Refresh the phone from the computer**, without a cable, on the same Wi-Fi (see "Android"): off by default, local network only, signed in with a PIN or QR code. The backup sent contains the whole catalog and travels unencrypted over the network. For this the Android app asks for Internet access, used only to reach the computer.
- **Mac**: 0.20.0 was not published for Mac (the package was built but never added to the release). Publishing for Mac is fixed; it still depends on a Mac machine provided by GitHub at publishing time. If a release has no Mac package, its notes say so.

### 0.20.0
- **Undo a bulk operation**: **Ctrl+Z** (outside a text field) or **… > Undo: …** reverts the last deletion, bulk edit, TMDb update, import… even one stopped partway. Above 5,000 titles, Cinedex warns first.
- **Your corrections are protected field by field**: a title, overview, poster or genres edited by hand are no longer overwritten by a TMDb update (**Locked** boxes, Status tab).
- **Natural sort**: "Rocky 2" comes before "Rocky 10".
- **New tools** in the **…** menu: **Check video integrity** (empty, truncated or unreadable files, read-only), **Files to replace** (adjustable score, reasons, CSV export), **Sync watched films with Jellyfin** (or Emby) and **Import Letterboxd history**.
- **Watched folders**: as an option, new files copied into a watched folder are offered for import.
- **Android: "Do I already have it?"**: **Scan a code** photographs the barcode of the box and opens the copy's details, offline. A backup imported on the phone is checked before it replaces the phone's catalog.
- **Large selections**: favorite, watched or owned on thousands of titles, undo and reloading the list no longer freeze the window. TMDb updates, file checking and the technical refresh can be stopped.
- The catalog format changes (undo, integrity, locks, sort): a copy is made before the update, and an older version of Cinedex will not open the updated catalog.

### 0.19.0
- **Large catalogs open quickly.** The window responds as soon as it opens ("Loading the catalog…") and the list arrives next: with 50,000 titles the window is usable in half a second instead of three. An action on many titles no longer freezes the window, and Home shows up without waiting for its statistics.
- **Faster search, and accents ignored in cast and crew names**: "penelope" finds "Penélope Cruz", "bjork" finds "Björk". A single letter searches titles only; a search overtaken by typing is dropped at once. Scrolling the posters only decodes the ones that stay on screen.
- **Renaming files takes the subtitles and images along** (.srt, .ass, -poster.jpg…) with the video, and a rename that fails halfway puts everything back. A change of capitals alone is done.
- **Web showcase**: 5 wrong codes lock the device that typed them, not the whole house; a session closes after 12 hours without a visit.
- **CSV and TSV export**: a text starting with =, +, - or @ can no longer run as a formula in a spreadsheet.
- **Safer**: restore checks the backup before touching the catalog; the gift drive is prepared beside the target then switched in, and can be interrupted; switching catalogs is refused while an operation is running. The gift drive is translated into all 10 languages.
- The catalog format changes (search and sort indexes): a copy is made before the update, and an older version of Cinedex will no longer open the updated catalog.

### 0.18.6
- **Renaming a catalog works.** In the catalogs window, the **Rename** button stayed greyed out with no explanation for the open catalog: it now renames it, and says what is missing (name to type, name already taken). A rename that fails says so on screen with its cause, instead of silently reopening the old name.
- .zip backups follow the renamed catalog: they stay in the restore list and in the rotation. Backups of a catalog "Films" are no longer mixed up with those of "Films-2024".

### 0.18.5
- **Search shows the right titles first.** Results are sorted by **Relevance**: exact title, then start of the title, original or alternative title, words of the titles, then summary. A film that only had the word in its summary no longer comes before the one that has it in its title. The previous sort comes back when the search is cleared.
- Search also finds films by cast and crew names ("Pacino"), and ignores accents in the ranking ("amelie" puts "Amélie" first). The web showcase searches the same way.

### 0.18.4
- **The gift drive exports from installed Cinedex.** The export refused to start ("must be run from the published Cinedex"): the installation is a folder of files, which cannot run on its own from the drive. It now contains the single-file executable that the export copies.
- **Only USB drives are offered**, external hard drives included (Windows counts them as fixed disks, and some were missing). The partitions of the computer's own disk are no longer listed. A sleeping drive shows as "not ready", and **Refresh** reads the list again after plugging one in.

### 0.18.3
- **The export offers the country**, along with spoken languages, studio, certification and the TMDb, Metacritic and Rotten Tomatoes ratings (check them in **Settings > Export**). Countries and languages are exported as names ("France, Japan"), not codes.

### 0.18.2
- **Linux: Cinedex's icon in the dock.** Linux archives include `install.sh`, which adds the launcher (applications menu, pinning to the dock) and the icons; Cinedex's windows now carry their icon too. New `.tar.gz` archive that keeps execute permissions.

### 0.18.1
- **The Home button opens the Netflix-style web view** in the browser (can be turned off in Settings > Network).
- **More reliable progress messages**: the final report of an update (cast pages, collections, import, backup) is no longer replaced by a late progress message, and the import counter no longer skips a step.

### 0.18.0
- **Netflix-style web view.** **…** menu > **Netflix-style web view…**: the catalog is shown in a browser, with large posters and rows, a banner and a trailer, on this computer or, if you allow it, on the TV, tablet or phone at home (QR code or 6-digit code, renewed at each start). Read-only, no access from the Internet. See “Netflix-style web view”.
- **Settings > Network**: local network and port of the web view.

### 0.17.1
- **VLC is also in the Windows installation** (Setup.exe and automatic updates): "Export to a gift drive…" adds it to the gift from installed Cinedex, not only from the portable version.

### 0.17.0
- **Gift drive.** Copy your films to a USB drive, make a catalog of it, then **Export to a gift drive…** (toolbar **…** menu): Cinedex adds Cinedex.exe, a copy of the catalog without your personal data, VLC, a **Catalogue.html** page and a **LISEZ-MOI.txt** to the drive. The recipient plugs the drive in, starts Cinedex.exe and watches: nothing to install, nothing to set up, no Internet access. See "Gift drive".
- **The chosen sort is kept for the next launch**: a sort by IMDb rating stays, with its direction.
- This version also brings the 0.16.4 fixes, which had not been published: sorting by IMDb, TMDb, Metacritic and Rotten Tomatoes rating, and duplicates handled in the central area (details below).
- The 64-bit Windows package includes VLC (about 200 MB), for gift drives.

### 0.16.4
- **Sort by IMDb, TMDb, Metacritic or Rotten Tomatoes rating.** These ratings could not be used for sorting. Chosen in "Sort by", they order from best to worst; films without a rating stay at the end of the list, whatever the direction.
- **Duplicates are handled in the central area.** The **Duplicates (n)** entry of the left sidebar no longer has a submenu: one click shows every group at once, with its records (as a list or as posters), why they were matched and a **Merge this group…** button each. **Settings > Maintenance** points there, so there is only one place to decide them.

### 0.16.3
- **Previous and Next stay in the view the record came from.** Opened from a Home band, the record steps through that band; from the list, through the list in its sort and filter; from a collection, an actor's filmography, “You may also like” or the TMDb suggestions, through that list. Before, you always landed on the alphabetical neighbour in the main list.
- **A counter tells where you are**: “3 / 12 · Home › Latest additions”, next to the buttons. The list is frozen when the record opens: marking a film seen in “Not yet watched” does not lose your place, Next carries on. A title deleted in the meantime is skipped, and the buttons are greyed out at both ends (no wrapping around).
- **The record window stays open from one film to the next**: size, position and tab stay put. The record you leave is saved if it changed; an invalid entry keeps you there, with the message at the bottom. The main list's filter and search are no longer cleared; the selection behind follows the film when it is shown there.
- **Alt+← and Alt+→** join Ctrl+Page Up / Page Down.

### 0.16.2
- **Play from the record.** The full record (double-click, F2, Alt+E) now has a clearly visible **Play** button at the top, with Ctrl+P. It takes the same path as the right panel: if the drive is missing, the “plug in the drive” question opens in front of the record.
- **Presence badge.** Next to each Play button, a badge checks live whether the file is there: **Available**, **Missing – plug in “MediaID”**, or **Missing (timed out)** when a network drive does not answer. The check runs in the background and the result is saved, so the “Missing files” filter stays accurate.
- **Home: a click opens the film's record** instead of only going back to the list. The list behind it stays on that film.

### 0.16.1
- **Updating actors and directors moves on from one batch to the next.** The button that downloads TMDb records (biography, dates, photo) handles 2,000 people per run. It took them from the 2,000 people displayed, always the same ones: once those were done, running it again found nothing, while the rest of the catalog was waiting. Each run now takes the next 2,000 among those still to do, the most present in the catalog first.
- **The message says where you stand**: "5,300 left: run it again for the next batch", then "All records are up to date". The search and the tab (actors or directors) still limit the update to what they designate.
- A person TMDb no longer knows is no longer asked for on every run, and is not counted among the downloaded records.

### 0.16.0
- **Collections are shown in the main window.** The sidebar's **Collections** link opens a gallery of cards in the centre, instead of a separate window: each saga has its backdrop (or poster) and its count, "2 / 3 films". A click enters the collection: its films show in the ordinary list, with all the usual actions.
- **One click to come back.** Above the list, a bar says where you are and carries the **‹ Collections** button (or **Alt+Left**) to return to the gallery.
- **A gallery of genres, with a visual for each.** Expanding **Genres** in the sidebar shows a card per genre in the centre, made of four posters of its best rated films, with its number of titles. A click enters the genre.
- **The sidebar and the centre stay in step**: entering a genre by its card selects it in the Genres submenu; choosing another in the submenu changes the list and the bar above; **‹ Genres** returns to the gallery.
- The collections window stays for what only it does: missing films, update from TMDb, renaming, deleting. It opens from **Manage collections…** in the gallery, or **Collection details…** when you are inside one.

### 0.15.0
- **Playing a film whose disc is not plugged in asks for the disc.** Before every playback, of a film or an episode, and before opening a file's folder, Cinedex checks that the file is there. If it is missing, a window names the disc to connect (its MediaID) and recalls the expected path, with three answers: **Try again** once the disc is plugged in, **Search the other drive letters**, or **Cancel**.
- **Searching the other drives**: on Windows, the same path is looked for under every ready drive letter (`E:\Films\Heat.mkv` under `F:`, `G:`…). On macOS it is looked for in the discs of `/Volumes`, on Linux in those of `/media`, `/run/media` and `/mnt`. If the file is not there, the window says so and stays open.
- **The recorded location does not change.** A file found on another drive is played from there this once; the catalog's path and MediaID remain those of the cataloguing.

### 0.14.1
- **Nothing new on screen: the main window's code has been split up.** The right-hand record and the left sidebar each have their own module, after the duplicates in 0.14.0. This closes the work opened by the audit: the window now only carries the list, the selection and the actions, which makes the next changes safer.

### 0.14.0
A version born from a full audit of the code: the window no longer freezes on a large catalog, image memory is kept in check, and five everyday gestures take fewer clicks.

- **The window no longer freezes on view changes.** Changing the filter, the sort or the sidebar entry reread the whole list in place: a 150 to 700 ms stop on 12,000 titles. The reading now happens in the background.
- **Editing a record no longer rereads the whole catalog.** Only the lines touched are reread; a renamed title still finds its rank.
- **Select all is instant.** Ctrl+A on 12,000 titles took about three seconds.
- **Keyboard browsing is fluid.** Holding the down arrow no longer loads every record passed in full: cast, nearby films and technical info arrive when you stop.
- **Image memory is capped at 256 MB.** The cache kept 600 images whatever their size, which let the screen saver hold gigabytes. Large images are no longer decoded on the display thread, and an unreadable poster is now just a missing poster.
- **An unforeseen error no longer closes Cinedex**: it is shown, written to the log, and the application carries on.
- **Merging films really backs the database up first.** Merging from the "Duplicates" sidebar entry and from the right-click announced that backup without making it; only the settings one did. All three now take the same path. If you merged from the sidebar or by right-click since 0.10.0, no "before merge" backup was created at that moment.
- **Chaining records**: in a record, **Previous** and **Next** (Ctrl+Page Up, Ctrl+Page Down) save and open the record of the neighbouring title in the list.
- **Leaving a changed record asks first**: clicking a film in the Collection tab, the Recommendations tab or an actor's page offers to save, discard or stay.
- **Shortcuts for the right-click actions**, written in the menu: **F2** open the record, **Ctrl+M** merge the selection, **Ctrl+Shift+C** copy the paths, **Ctrl+E** export the selection, **Ctrl+I** reread the technical info, **Ctrl+L** add to the last list used.
- **Play, watched, favorite on hover** over a line or a poster: one click, without changing the selection.
- **The window folds on a small screen**: under 1,150 px the right-hand record folds, under 1,000 px the sidebar becomes a column of icons (**F8** by hand). What the width folded comes back with the room; what you folded yourself stays folded.
- "See also", on right-click, listed the director and actors of the film shown before. Going to a title from a duplicate group did not show it if it was outside the group.

### 0.13.1
- **"You will also like" and the TMDb suggestions are back in the right pane**, without leaving the record's Recommendations tab. Version 0.13.0 had moved them; both places have their use. Under your eyes, on the right, without opening anything; in full size, in the tab, when you double-click the film.

### 0.13.0
- **Collection tab in a film's record.** When the film belongs to a saga, its record shows the films of that collection with their posters: the ones in the catalog, and the ones the saga's TMDb record announces and you do not have. Ordered by year, the way a saga is watched. A click opens the record of a film you own; the missing ones are there to tell you what to look for. The tab does not appear for a film alone in its collection: it would teach nothing.
- **Recommendations tab in the record**, gathering "You will also like" and the TMDb suggestions. They were in the right pane, in a column too narrow for legible posters; they now have room to spread out. A click on a nearby film opens its record, a click on a suggestion you do not own adds it to the wish list, as before.

### 0.12.1
- **The collection count follows the filtering.** Under the "Only incomplete collections" box, the number always announced the catalog's total, even in front of a shortened list. It now says what the list shows, and recalls the total as soon as a filter removes something: "12 of 48 collection(s)". The search by name is counted the same way.

### 0.12.0
- **Duplicates are in the left banner**, next to "Films without info", as well as in Settings > Maintenance. Opening the menu looks for the films present more than once in the catalog, and each group is named there by its first title, with the reason for the match. You come back to it after every import: a detour through the settings to see what is left to decide was one detour too many.
- **Choosing a group shows only its records** in the main list. Every usual action applies there — open the record, play, technical info, right-click — enough to compare before deciding.
- **All the options are there**: search again, **merge this group** alone, or **merge every group** at once. Each merge is confirmed, the database is backed up first, and no file on disk is touched. The list is reread at once to show only what is left to decide.

### 0.11.1
- **Updating a record no longer reclassifies it.** A film without a TMDb number but with an IMDb number is found by that number, which TMDb can do; if it is a TV movie, its record comes from TMDb's television section, and the title then became a series in the catalog. The kind you gave a title is now kept by every update, including when you pick the record yourself from the list of matches to review.

### 0.11.0
- **Six more right-click actions**, all on the whole selection:
  - **Copy the file paths**: the full path of each video file, one per line, in the clipboard. Enough to take the list into a script, a transfer or a player.
  - **Mark as owned** / **Back to the wish list**: in one click, without going through the batch edit.
  - **Add to a list**: a submenu of your personal lists; the titles go at the end of the one you choose.
  - **See also**: the other films by the director or by the leading actors of the film aimed at. The menu names them, and a click replaces the view with that search.
  - **Export the selection…**: opens the export already set on the selection, instead of the whole catalog or the whole display.
  - **Rename the files…**: renames the video files **on disk** after their record, as `Title (Year).mkv`. Several files for one film are numbered. The files that go with it are renamed too, otherwise a player such as Kodi or Jellyfin would lose them: the `.nfo`, subtitles (`.srt`, `.fr.srt`, `.ass`…) and Kodi-style images (`-poster.jpg`, `-fanart.jpg`…). A film is renamed entirely or not at all: if one of its files cannot be renamed, those already renamed get their name back. A change of capitals alone (`heat (1995).mkv` → `Heat (1995).mkv`) is done too. The list of renames is shown first, and anything doubtful is set aside with its reason — file not found, already correctly named, name already taken. This is the only action in the menu that touches the disk, and it cannot be undone.
- **A dated folder no longer renames the films it holds.** The scan takes the folder's year when the file carries none, which is right for `Heat (1995)/Heat.mkv`, but a folder such as `Films 2024` gave its name to all its films. The folder name is now kept only if it speaks of the same film, or if the file name names nothing (`movie.mkv`, `VTS_01_1.VOB`, a plain number).

### 0.10.0
- **Right-click on a film** (desktop): a menu acting on the whole selection — details, play, folder, watched, favorite, batch edit, TMDb update, .nfo update, technical info, clear the record, **merge the selected films**, delete. A right-click outside the selection selects the film aimed at; on a film already selected, the batch is kept.
- **Merge a selection** without going through the duplicate search: you name the records, Cinedex gathers them. It does not check that this is the same film and warns you, the database being backed up first.
- **TV movies found by the scan**: when no film matches the file name, the import looks at TMDb's television section, where they live. The entry stays a film in the catalog. Your files that stayed without a record should now identify themselves.

### 0.9.3
- **Updating the .nfo files no longer creates anything by itself.** The command rewrites the files that exist, then, if some films in the selection have none, says so and asks once whether to create them. Updating is not creating, and saying nothing would have suggested everything was up to date.

### 0.9.1
- **Update the .nfo files**: a new entry in the "Actions on the selection" menu, which rewrites the **existing** .nfo files from Cinedex's records, **replacing** what they contain. "Write the .nfo files" only filled the empty fields, which left stale values in place. Updating is not creating: if some films in the selection have no .nfo, Cinedex says so and asks whether to create them. Works on the selection from any view, including a disk from the MediaID submenu, and a `.nfo.bak` copy is made if the setting asks for it.
- **The open card refreshes as a whole** after an update from TMDb: cast, crew, poster and list of collections, not just the fields. You previously had to close and reopen it to see the new cast.

### 0.9.0
- **TV movies**: a record's TMDb number now accepts the form `tv/322888`, and the address of a TMDb page pasted from the browser. TMDb files TV movies under its television section, with numbers independent from those of films: a bare number was therefore not enough to find them. The title **stays a film** in the catalog, and the section is kept along with the number — later updates go back to the right place by themselves, instead of landing on another film or on nothing.
- The TMDb search accepts the same forms: `tv/322888`, `movie/949`, or the full address.
- Two titles with the same number in different sections are no longer seen as duplicates.

### 0.8.4
- **Merge a single group of duplicates**: pick a title in the list, then **Merge this group…**. The other groups are untouched. Not every proposed match is equally convincing, and it had to be possible to decide group by group instead of taking or refusing them all. The list is read again at once, to show only what is left to decide.
- The tooltip of **Find duplicate films** still said "same IMDb id, or same title and same year": the rule is the same TMDb **or** IMDb number, title and year serving only when no identifier exists.

### 0.8.3
- **Merging duplicates**: the text said "one encoding version per part". These are not parts of a split film, they are **versions** of one film, one file per version. The tooltip, the help and the details now say so: a second file shows as "File 2", not "Part 2".
- Cinedex is released under the **MIT licence**, and the release pipeline is ready for the Windows packages to be signed by the SignPath Foundation: the SmartScreen warning will go once membership is granted.

### 0.8.2
- **A file is no longer lost when TMDb has nothing for it.** Record withdrawn, stale id, service error: the film used to land in the "failures" column and was not added at all. It is now added **without a record**, with its file, and counted under "without a TMDb record". The report names the file and says why. **Update from TMDb** lets you try again later.
- The **import report** can be selected and copied (Ctrl+C), scrolls when long, and no longer hides the reported files beyond the first five.

### 0.8.1
- **Ordered personal lists**: your lists keep the order you give them. Opening a list sorts it by that order, two buttons move the selection up or down (several titles at once keep their arrangement), and a title added goes to the end. Lists that already existed start from the order they had on screen, so nothing moves until you reorder.

### 0.8.0
- **IMDb Top 250**: **Settings > Metadata > Build the IMDb Top 250 (estimated)** recomputes the chart from IMDb's public files, with the official formula (Bayesian average, 25,000 votes minimum). The first run downloads about 200 MB. The list is labelled **estimated** because it is: IMDb does not publish its chart, only its formula, and applies further weightings it keeps to itself. The result closely resembles the real list without being identical.
- **What the list says about your catalog**: the **Lists** submenu in the left sidebar shows the films of the list you own, and displays "187 of 250 in the catalog, 63 missing". A button fetches the TMDb record of each missing one, marks it as not owned and tags it with the list's name: you find them in **Wishlist**, and the tag says where they came from.
- **My lists**: your personal groups are now in the left sidebar, instead of being reachable only through the advanced search.
- The **Reference list** field joins the advanced search, combinable with everything else.

### 0.7.0
- **Home page**: a **Home** entry at the top of the left sidebar opens four bands of posters — **To watch tonight** (never watched, well rated, and the disk is plugged in), **Resume a saga**, **Just added** and **Forgotten**. The draw holds for the day then changes: a frozen page makes nothing rediscoverable, a page that keeps moving becomes tiresome. A band with nothing to show is not displayed.
- **Viewing history**: the **Status** tab of the details keeps every viewing with its date. Watching a film again adds an event instead of replacing the first one, and every playback from Cinedex leaves its trace. A wrong line can be erased, a past screening added at its date.

### 0.6.1
- **"You will also like"**: the details panel suggests close films from your own catalog, the closest first, each with the reason for the match. It is computed from the database (genres, keywords, director, lead actors, saga, period), so it is offline and instant. A single shared genre is not enough to be suggested: it takes two genres, or a genre and a keyword, or the same director.
- **TMDb keywords**: they now have their own place in the database, apart from your tags. **Settings > Metadata** offers to fetch them in one pass for the records that have none, which makes the matches markedly finer.
- **TMDb suggestions**: on request, the details panel shows what TMDb proposes around this film. The ones you own are ticked, the others are added to the wishlist with a click.
- **Trailers**: a button in the right panel opens the trailer in your browser. It was already fetched from TMDb with the rest of the record, but nothing played it. Only known video platforms are opened. **Settings > Metadata** adds "Fill in the missing trailers", which goes back over the records already linked to TMDb that have none.
- **Browsing the catalog**: the left sidebar gains four expandable submenus, **Genres**, **Decades**, **Countries** and **Languages**, built like MediaID. They list only what the catalog holds, countries and languages are named rather than coded, and decades run from the most recent to the oldest.

### 0.4.33
- **Update a card from the card itself**: in the editor, an **Update** button next to the TMDb number fetches the record and reloads the form — description, genres, cast, poster. It follows the number shown: typing another one and updating attaches the title to a different record without leaving the editor. Unsaved entries are replaced by what comes from TMDb, and a locked title is left unchanged.

### 0.4.32
- **Duplicates follow the identifiers**: two entries are a duplicate when they share their **TMDb record or their IMDb id**. Two films with the same title and year but different identifiers are no longer paired: they are distinct films. Links propagate, so three entries linked two by two form a single group.
- Title and year are now used only for entries **without any identifier**, where nothing can contradict them: two scanned files never identified still find each other.

### 0.4.31
- **MediaIDs in alphabetical order**: the left sidebar sorts the discs by name, ignoring case, instead of by how many titles each holds.

### 0.4.30
- **Several entries may point to the same film**: the database no longer requires a TMDb number to be unique, and Cinedex no longer refuses to create an entry that already exists. Your two sources are therefore two **full twins**, both linked to TMDb and refreshable, until you merge them — where the second one used to be left without a number, and so out of reach of “Update via TMDb”.
- **Adding a duplicate by hand is allowed**: adding from TMDb a film already in the catalog creates a new entry instead of reopening the existing one. Series keep a single entry, since they gather their episodes.
- This version **migrates the database schema** (a backup is made just before, in the backups folder).

### 0.4.29
- **One file, one entry on import**: a video file of a film already in the catalog, at another location, now gets its **own entry** instead of being attached to the first one. Cinedex catalogs files: it is **“Merge duplicate films”** (Settings > Maintenance) that then gathers those entries into a single film with several sources. The second entry takes the TMDb record (overview, genres, poster, ids); so both show up among the duplicates. (Since 0.4.30 it keeps the TMDb number as well.)
- **Parts named in the file** (CD1, CD2, part2…) still join the film they continue, in order, whatever the order the folder was walked in.

### 0.4.28
- **More readable MediaID view**: the left sidebar no longer shows the number of titles next to each disc, which was truncating long names.

### 0.4.27
- **View by MediaID**: the left sidebar has a **MediaID** submenu listing your discs. A click shows only that disc's films; a Library view leaves it.
- **MediaID column**: in **Settings > Film list**, the “Location” column gives way to the **MediaID**, that is the disc holding the file. A title spread over several discs shows them all.

### 0.4.26
- **More columns in the list view**: original title, studio, age rating, collection, location and date added join the columns already offered, to be ticked in **Settings > Film list**. They are read with the rest of the row, without slowing the list down.
- **Export the displayed list**: the toolbar's **•••** menu offers “Export the displayed list…”, which opens the export already set on the current list (current search, filter and sort). The columns and the format (Excel, CSV, TSV) are chosen there.

### 0.4.25
- **Smoother search on big catalogs**: typing no longer blocks the interface. The search runs off the display thread and a newer keystroke cancels the previous one; above all, the list no longer checks on disk that each poster exists, which cost thousands of accesses per letter. On a 12,000-title catalog, preparing a search goes from 1,484 to 202 ms, and no keystroke holds up the display any more.

### 0.4.24
- **Export a person's filmography**: an actor's or director's page has an “Export the filmography” button that saves the list shown as Excel (.xlsx), CSV or TSV. Since the filmography only shows the titles in the catalog, the export covers only the films owned. The columns are those of the catalog export.

### 0.4.23
- **Empty the entry**: a button in the right panel, between “Edit” and “Link or update from TMDb”, erases everything that came from an outside source (description, ids, sites' ratings, genres, cast, poster). The title, your own entries and the video files with their MediaInfo stay; the entry joins “Films without info” and can be filled again from TMDb.
- **Poster and TMDb number editable**: in the editor, the poster can be replaced by an image from the disk or removed, and the TMDb number can be typed in — cleared, the entry detaches from TMDb; changed, it follows another entry at the next update.

### 0.4.22
- **Fold the right panel away**: it can now fold against the right edge, down to a narrow strip, to browse the posters across almost the full width. Three ways to do it: the button in the sub-bar (right of the list and poster views), the **F9** key, or dragging the handle to the right past a threshold. The strip's button, a double-click on the handle or F9 bring it back at its previous width. The state is remembered with the catalog.

### 0.4.21
- **Merge duplicate films** (Settings > Maintenance): each group of duplicates becomes a single entry that keeps every video file, one film in several versions, one file per version. **Merge this group…** handles only the group of the title selected in the list, and leaves the others as they are. The report says how many files have exactly the same MediaInfo characteristics as another of the same film, so which ones are mere copies rather than another version. No file on the disk is touched, and the database is backed up first.

### 0.4.20
- **The same film in several files no longer creates a double**: on import, a file whose title and year match a film already in the catalog is attached to it as an extra file, instead of creating a second entry. Explicit parts (CD1, CD2…) keep their number, and a remake from another year stays a separate entry.

### 0.4.19
- **Re-scanning the same folder no longer re-checks the files already imported**: a file already attached to a title shows up marked "already in the catalog" and unchecked, so "Import the selection" only takes the new ones. This holds even when the disk is recognized under another name, the case where the old detection let the file through.

### 0.4.18
- **"Films without info" goes by content**: the view (and the button in Settings > Metadata) lists the titles that have neither a synopsis nor a genre. The download date was no use: a .nfo read at scan time sets it too, without bringing anything descriptive, and those films stayed invisible.

### 0.4.17
- **"Films without info" fixed**: the view (and the button in Settings > Metadata) now finds the entries never downloaded from TMDb. A film whose TMDb or IMDb number is known — read from a .nfo or typed by hand — but whose entry was never downloaded now appears there; before, it was wrongly left out.

### 0.4.16
- **Films without info**: a Library view (left sidebar) lists the titles that have neither a synopsis nor a genre: scanned, added by hand, or identified by a .nfo that only gave ids. Either one is enough to leave the list. It can be hidden in Settings > Left sidebar, like the other views.

### 0.4.15
- **Update of never-imported media** (Settings > Metadata): a button runs the TMDb update on the titles without a TMDb entry only — scanned or added by hand. The settings close and the update starts, with its progress bar.

### 0.4.14
- **Multiple selection**: the right panel shows how many titles are selected and lists them; each selected poster carries a cross in a circle (top-right corner), which removes the title from the selection in one click.
- **Progress bars**: the TMDb update, the technical-info refresh and the folder import show a progress bar with the current step.

### 0.4.13
- **Purge the catalog** (Settings > Maintenance): empties the open catalog completely (titles, copies, people, collections, loans, images) after two confirmations; its settings are kept. The database is backed up just before; images are not.

### 0.4.12
- **People in the right panel**: in the actors or directors gallery, a click shows the person in the right panel (photo, dates, biography, TMDb and IMDb links, their films); a double-click still opens their full page.

### 0.4.11
- **Actors and directors in the central area**: the left sidebar links show people in place of the posters, with a search box at the top; the Library filters bring the posters back. Choosing a film on a person's page goes back to the posters on that film.

### 0.4.10
- **Actor icon**: a small figure replaces the "i" in the sidebar, the cast and the people pages, in every icon set (Buddha included).

### 0.4.9
- **Cinedex on Android**: a browsing app (.apk file) that imports a backup made on the computer; see "Cinedex on Android".

### 0.4.8
- First version published on GitHub: installers for Windows, Linux and macOS, and portable archives.

### 0.4.7
- Poster view: posters grow to fill the full width of the grid, with no gap on the right, and keep their shape.

### 0.4.6
- **Resizable right-hand panel**: drag the handle between the list and the details panel (300 to 760 px); the width is remembered for the catalog, and a double-click on the handle restores the default width. The poster grid adjusts how many posters fit on each row.
- The "Wishlist" link is removed from the left sidebar.

### 0.4.5
- Right-hand panel: the **genres** of the selected title are shown as chips, between the buttons and the ratings.

### 0.4.4
- **Design tokens**: every margin, spacing, corner radius, text size and exception colour now comes from a single dictionary, on a 4 px grid. Irregular spacings are aligned and the last decorative shadows removed. A test checks at every build that no hard-coded value comes back.

### 0.4.3
- **New visual direction**: neutral stone ground, near-black ink and a single velvet-red accent kept for data; selected menu and list items as a grey pill; one near-black primary button per screen; pale chips; a scale of 5 text sizes and 3 corner radii across the app. The appearance presets become "Stone" (menus) and "Velvet red" / "Amber" (accent).

### 0.4.2
- Adding from disk: **Use the nfo file if there is one** checkbox (checked by default). Unchecked, .nfo files next to the videos are ignored: title and year come from the file name.

### 0.4.1
- **Directors**: page with biography and films directed, opened with a click from a film's details (Cast tab) or the right panel; directory of directors in the left sidebar, shown or hidden in the settings.
- The "Owned" link is removed from the left sidebar.

### 0.4.0
- **Large catalogs**: virtualized list and posters (only visible items exist), posters loaded in the background, targeted updates; tested on 12,000 films.
- **Installation and automatic updates** (Cinedex-win-Setup.exe), Linux and macOS versions.
- **Series tracker**: episodes to watch, Seen button, calendar of upcoming airings.
- **Accessibility**: screen-reader names for every button, checked contrast, poster view from the keyboard.

### 0.3.1
- **Network** tab in Settings: HTTP or HTTPS proxy (server:port), off by default, with a connection test.

### 0.3.0
- **Backups** tab: complete backups (database, images, preferences as chosen), on demand or scheduled, with rotation and restore.
- **Export** tab: film list as CSV, TSV or Excel, with a choice of columns.
- **Film list** tab: choice of the columns shown in the list view.
- **Appearance** tab: four coherent icon sets, menu color, accent color and font.

### 0.2.6
- **Maintenance** tab in Settings: rename the open catalog, back up, unused actors, duplicate actors and directors, duplicate films, renumbering in the current sort order, empty collections, tags and groups, unused images, integrity check and compaction.

### 0.2.5
- **Screen saver**: full-screen slideshow of the posters after 5 minutes of inactivity while the Cinedex window is active. On/off, idle time, interval and titles are set in Settings > Screen saver.

### 0.2.4
- **Collections** (TMDb sagas): overview, poster and backdrop downloaded from TMDb, owned and missing films of each saga, and a **Collections** link in the left sidebar. Turn it on or off in Settings > General.
- More reliable connection to TMDb on networks where IPv6 is advertised but does not work.

### 0.2.3
- **Statistics** tab in Settings: key figures for the catalog and breakdowns by genre, decade, definition, medium and drive.

### 0.2.2
- Activity log: every action taken in Cinedex is recorded (on by default), and today's log can be exported (Settings > General).

### 0.2.1
- Tooltip when hovering over a film in the list: title, genres, IMDb rating and synopsis (turn it on in Settings > General).

### 0.2.0
- New name: Bobine becomes **Cinedex**, with a new icon. Data, catalogs and keys are carried over automatically.
- Interface in 10 languages, chosen in Settings; Arabic right to left.
- Built-in help (F1).
- **To review** window: no more guessed TMDb entries; known IDs are processed first, choices offered at the end, with links to TMDb.
- **MediaID**: drive name of each file, USB drives recognized whatever their letter.
- **Advanced search** on every field, combined with AND or OR.
- Full details: ratings, clickable cast, file and MediaInfo details, CD1/CD2 parts, loan management.
- Settings in tabs; customizable left sidebar with a Definition submenu; dark mode; window maximized at startup and F11.
- Runtimes in hours and minutes; IMDb, Rotten Tomatoes and Metacritic ratings.
- Faster on large catalogs (database indexes, search as you type).

### 0.1.0
- First version: catalog, folder import, TMDb entries, series, loans, several catalogs, .nfo files.
