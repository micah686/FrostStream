# YT Zero ideas for FrostStream

Compared on 2026-12-19 against FrostStream `94db70e3`. Check the IDs you want to plan. The order reflects suggested value for an archive, not implementation effort.

**Scope** · Web only. Every playback path serves media FrostStream already holds. No upstream playback, new provider integrations, community posts, native apps or external library connections. Following a channel here means filtering the local catalog. It never starts a download.

**Evidence** · I compared the [YT Zero feature guide](https://github.com/Pelski/ytzero/wiki/Features) and [project overview](https://github.com/Pelski/ytzero#features) with FrostStream's [web routes](../Frontend/src/routes), [API clients](../Frontend/src/lib/api) and selected backend definitions. These are documented YT Zero capabilities adapted for FrostStream. A gap means I found no equivalent user workflow in the reviewed code. This was a source review without running either app.

## Suggested first selection

**F01–F04 + U01** make a coherent inbox. A viewer can follow archived creators, set aside a long video for the weekend and dismiss the rest without touching shared media. **F08, U02 and U03** also work independently if playback is the priority.

## Library and organization

Based on [YT Zero's inbox, tags and rules](https://github.com/Pelski/ytzero/wiki/Features) compared with FrostStream's [Library](../Frontend/src/routes/library/+page.svelte), [watch state](../Frontend/src/lib/api/watchState.ts) and [user playlists](../Frontend/src/lib/api/userPlaylists.ts).

- [ ] **F01 · Personal inbox** — Follow selected local channels. Show newly available items together, sortable by original publication or library arrival. Arrival order keeps older imports visible.
- [ ] **F02 · Dismiss and restore** — Clear items from one viewer's inbox. Keep a recoverable list separate from watch completion, dislikes and file deletion.
- [ ] **F03 · Scheduled Watch Later** — Offer today, tonight, tomorrow, tomorrow evening and weekend. Surface due videos automatically. A manually named playlist currently has no time behavior.
- [ ] **F04 · Bulk cleanup** — Filter by date, channel, visibility or personal tag, preview the affected videos, then dismiss or mark watched. Existing watch controls handle individual items. Tag filtering depends on F05.
- [ ] **F05 · Personal tags with inheritance** — Label videos or entire channels. Bulk-edit channels and preserve manually assigned video labels when inherited labels change. Keep these separate from source metadata.
- [ ] **F06 · Automatic sorting rules** — Match titles or descriptions to assign tags, dismiss items or keep only matches from certain channels. Apply visibility rules only to the viewer's inbox.
- [ ] **F07 · Rule-populated playlists** — Extend manual playlists with automatic additions. For example, add every archived episode whose title contains “Workshop” from a selected channel. Reuse F06 matching.

## Playback and privacy

Compared [YT Zero playback options](https://github.com/Pelski/ytzero/wiki/Features) with FrostStream's [watch page](../Frontend/src/routes/watch/%5BmediaGuid%5D/+page.svelte) and [channel audio](../Frontend/src/lib/api/channelAudio.ts).

- [ ] **F08 · Continue from the originating list** — Keep the order of History, Likes or a filtered library when opening a video. Offer forward, reverse and ask-before-next. FrostStream already follows playlists but otherwise uses Up Next or shuffle.
- [ ] **F09 · Private tab** — Suspend progress, completion, history and personal analytics writes in one tab, including on page exit. Leave other sessions alone. This concerns viewing history only.
- [ ] **F10 · Playback defaults by channel** — Save a preferred speed per viewer, allow custom rates and let individual channels override the default from the player or channel page.
- [ ] **F11 · Track preferences** — Remember caption language, caption visibility, preferred audio language and quality. Select among available local tracks and versions. Offer a subtitle rescan for newly added sidecars.
- [ ] **F12 · Audio handoff** — Switch from video to a ready local audio rendition at the same position and back. Add browser Media Session controls for background listening where supported. FrostStream already generates audio renditions.
- [ ] **F13 · Segment skipping** — Use stored segment times to skip selected categories such as intros, credits or sponsor breaks. YT Zero uses SponsorBlock. A local-only version needs imported or manually entered markers and must account for edited copies.
- [ ] **F14 · Viewing insights** — Measure time actually played, including rewatches and excluding seeks. Show trends by hour, weekday, creator and tag, plus scheduled items completed. Current [statistics](../Frontend/src/lib/api/statistics.ts) cover inventory and progress. Final position alone cannot reconstruct playback time.
- [ ] **F15 · Guest viewing links** — Optionally grant read-only playback for one video or playlist without an account. Keep disabled by default. Treat this as a separate access-control project because anyone holding the link could view shared media.

## Household and administration

See [YT Zero household and operations features](https://github.com/Pelski/ytzero/wiki/Features) and FrostStream's existing [admin tools](../Frontend/src/routes/admin).

- [ ] **F16 · Household lock** — PIN-gate sensitive settings on a shared browser while preserving personal playlist and tag editing. Keep existing server permissions authoritative.
- [ ] **F17 · Child viewing controls** — Limit viewing to approved channels, optionally hide short-form media, set daily budgets and approve extra time. Give guardians a panel showing active playback, remaining minutes and stop/unlock controls.
- [ ] **F18 · Folder-backed channels** — Register a server directory as one channel and rescan it in place as files change. The distinct benefit over the import wizard is the persistent folder-to-channel relationship.
- [ ] **F19 · Interface localization** — Let each viewer choose the web interface language separately from media and subtitle languages.
- [ ] **F20 · Live application logs** — Add an admin-only log viewer with pause and resume scrolling, alongside existing job-specific status. Redact sensitive values.
- [ ] **F21 · Release notes and update notices** — Show bundled changes in the admin UI. Make remote version checks optional, either manual or scheduled.

## UI ideas to select separately

Drawn from [YT Zero's illustrated feature guide](https://github.com/Pelski/ytzero/wiki/Features) and [player and display examples](https://github.com/Pelski/ytzero#yt-zero). Placement and labels below are suggestions for FrostStream.

| Pick | Surface | Proposed change |
| --- | --- | --- |
| ☐ U01 | Library cards | Add a clock menu for F03 and a dismiss action for F02. Offer immediate Undo. Keep both accessible by keyboard and touch. |
| ☐ U02 | Watch page | Add a wide theater layout that hides the side panel without entering fullscreen. Current focus mode depends on chat replay. |
| ☐ U03 | Player actions | Add “Copy link at 12:34” and “Save frame”. FrostStream already understands timestamp links. Ordinary copies retain existing access checks and need no F15. |
| ☐ U04 | Appearance | Offer compact, standard and roomy grids with a preview alongside themes and custom CSS. |
| ☐ U05 | Navigation | Let viewers reorder or hide sidebar entries, move occasional tools under More and choose playlist icons. |
| ☐ U06 | Search | Add direct channel matches above video suggestions, respecting local access. Selecting a channel opens its page immediately. |
| ☐ U07 | Mobile player | Offer automatic fullscreen on landscape rotation where the browser allows it. Keep the manual control available. |
| ☐ U08 | Short-form library | Give archived vertical clips a dedicated grid with watched indicators and a full-height player with swipe, arrow and keyboard navigation. |
| ☐ U09 | Video cards | Adapt YT Zero's DeArrow toggle to compare a locally edited title or cover with the preserved original. No community lookup. Requires both versions to be stored. |

## Already covered in FrostStream

Keep existing history and resume, individual watched controls, likes, personal playlists, playback repeat/shuffle/autoplay, search suggestions, comments, chat replay, casting, audio generation, themes, custom CSS, imports, jobs and statistics. The items above describe specific additions to those foundations.
