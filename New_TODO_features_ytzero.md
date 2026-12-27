# YT Zero vs. FrostStream — Feature gap analysis

I reviewed both repositories, including FrostStream's frontend, API contracts, library, creator management, playback controls and administration pages, along with YT Zero's documentation and implementation.

**The biggest opportunity for FrostStream is improving how users organize, discover and consume media after it has been archived.** FrostStream already has a more extensive archival infrastructure. YT Zero has several particularly good ideas around personal library management and the everyday viewing experience.

## Scope

I've excluded the following from the recommendations.

- External media streaming, embedding and proxying.
- Live and upcoming broadcast discovery.
- External RSS and media feeds.
- Plex, Jellyfin and TubeArchivist integrations.
- Native applications and browser extensions.
- YouTube community posts.
- Features dependent on watching content that FrostStream hasn't downloaded.

Where a YT Zero feature normally depends on an external service, I've identified how it could be adapted to archived media.

### Comparison baseline

| Project | Repository snapshot |
|---|---|
| FrostStream | [94db70e](https://github.com/micah686/FrostStream/tree/94db70e3afc285ac2e2c4d35cbb2a00f1c3c45a9) |
| YT Zero | [1213117](https://github.com/Pelski/ytzero/tree/12131179fee9d55cc5cc208ff994163f359a1232) |

One relevant observation is that YT Zero's maintainer has announced that the project is no longer under active development, although occasional fixes may still be released. I would treat it as a design and feature reference. [GitHub](https://github.com/Pelski/ytzero?utm_source=chatgpt.com)

### Legend

| Indicator | Meaning |
|---|---|
| 🟢 High | Strong candidate for FrostStream |
| 🟡 Medium | Useful enhancement |
| ⚪ Low | Optional or specialized feature |
| **New** | No equivalent implementation identified |
| **Extend** | FrostStream already has related functionality |
| **Adapt** | Requires changes to fit FrostStream's archival model |

The priorities are my recommendations. Each item has a permanent ID so you can select individual features for a future implementation plan.

---

# 1. Library organization and personal management

This is where I would concentrate the most effort.

YT Zero provides several layers of personal organization beyond conventional playlists, likes and watch history. Its tagging, scheduling, filtering and inbox management features translate particularly well to a large archive. [GitHub](https://github.com/Pelski/ytzero?utm_source=chatgpt.com)

| ID | Feature | Status | Priority | Recommended FrostStream behavior | Implemented |
|---|---|---|---|---|---|
| LIB-01 | Watch Later | New | 🟢 | Dedicated personal collection with a one-click save action. | ✅ |
| LIB-02 | Scheduled watching | New | 🟢 | Schedule videos for Today, Tonight, Tomorrow, Weekend or a custom date. | ✅ |
| LIB-03 | Personal video tags | New | 🟢 | Create custom tags independently of provider-supplied metadata. | ✅ |
| LIB-04 | Personal channel tags | New | 🟢 | Assign organizational tags to channels and creators. | ✅ |
| LIB-05 | Inherited tags | New | 🟢 | Automatically apply channel tags to its videos while preserving manually assigned tags. | ✅ |
| LIB-06 | Bulk tagging | New | 🟢 | Add or remove tags from multiple channels or videos simultaneously. | ✅ |
| LIB-07 | Automatic tagging rules | New | 🟢 | Apply tags based on titles, descriptions, creators and other metadata. | ✅ |
| LIB-08 | Smart playlists | Extend | 🟢 | Automatically populate personal playlists using configurable rules. | ✅ |
| LIB-09 | Pin videos | New | 🟢 | Keep important videos accessible from a dedicated section. | ✅ |
| LIB-10 | Dismissed videos | New | 🟢 | Remove videos from a user's primary browsing experience without deleting the underlying archive. | ✅ |
| LIB-11 | Restore dismissed videos | New | 🟢 | Browse and restore previously dismissed content. | ✅ |
| LIB-12 | Bulk library cleanup | Extend | 🟢 | Preview matching videos before marking watched, dismissing or restoring them. | ✅ |
| LIB-13 | Custom channel display names | New | 🟡 | Allow users to rename channels locally while retaining the original name. | ❌ |
| LIB-14 | Custom playlist icons | Extend | 🟡 | Choose icons and colors for personal playlists. | ✅ |
| LIB-15 | Timestamped bookmarks | Extend | 🟢 | Save multiple named positions within a video alongside existing notes. | ✅ |
| LIB-16 | Central bookmark library | New | 🟢 | Browse bookmarks grouped by video, channel, day or month. | ✅ |
| LIB-17 | Personal visibility rules | New | 🟢 | Automatically hide matching content from an individual user's browsing views. | ✅ |
| LIB-18 | Personal channel subscriptions | Extend | 🟢 | Let users follow channels already available in FrostStream independently of administrator-managed archival monitoring. | ✅ |

**Important distinction for LIB-10 and LIB-11:** YT Zero calls this action archiving or rejecting. Since FrostStream is itself an archiver, I would use **Dismiss** and **Dismissed** to avoid confusion with physical media deletion.

### Relevant source references

- [YT Zero — Features](https://github.com/Pelski/ytzero/blob/main/wiki/Features.md)
- [YT Zero — Bookmarks](https://github.com/Pelski/ytzero/blob/main/ui/src/pages/BookmarksPage.tsx)
- [YT Zero — Bookmark editor](https://github.com/Pelski/ytzero/blob/main/ui/src/components/BookmarkEditor.tsx)
- [FrostStream — User playlists](https://github.com/micah686/FrostStream/blob/main/src/Frontend/src/lib/api/userPlaylists.ts)
- [FrostStream — User notes](https://github.com/micah686/FrostStream/blob/main/src/Frontend/src/lib/api/notes.ts)

---

# 2. Discovery and browsing

FrostStream already has advanced search, similarity search, search suggestions and library sorting. YT Zero adds several ways to passively discover content without requiring a search.

| ID | Feature | Status | Priority | Recommended FrostStream behavior | Implemented |
|---|---|---|---|---|---|
| DSC-01 | Personalized inbox | New | 🟢 | Chronological view of newly archived content from personally followed channels. | ✅ |
| DSC-02 | Configurable inbox age | New | 🟡 | Show content added within the last day, week, month or custom period. | ✅ |
| DSC-03 | Hide watched videos | Extend | 🟢 | Persistent preference to exclude completed content from browsing views. | ✅ |
| DSC-04 | In-progress visibility preferences | Extend | 🟡 | Keep partially watched videos in chronological order or move them exclusively into Continue Watching. | ✅ |
| DSC-05 | Tag-based browsing | New | 🟢 | Filter library and inbox views using multiple personal tags. | ✅ |
| DSC-06 | Local personalized recommendations | Extend | 🟢 | Recommend archived media using viewing history, tags, likes and channel preferences. | ✅ |
| DSC-07 | Explainable recommendations | New | 🟢 | Explain why a video was recommended and allow users to adjust the contributing preferences. | ✅ |
| DSC-08 | Dedicated Shorts library | New | 🟡 | Separate browsing view for archived short-form vertical videos. | ✅ |
| DSC-09 | Shorts visibility controls | New | 🟡 | Hide Shorts globally, show them everywhere or allow them for selected channels. | ✅ |
| DSC-10 | Channel-aware search suggestions | Extend | 🟡 | Include matching channels as direct navigation results alongside existing media suggestions. | ✅ |
| DSC-11 | Alternative titles and thumbnails | Adapt | 🟡 | Optionally import DeArrow metadata during archival and allow users to switch between original and alternative presentation. | ✅ |
| DSC-12 | Creator and collaborator navigation | Extend | 🟡 | Make additional credited creators navigable where archived metadata supports it. | ✅ |

For **DSC-11**, set `Worker__ImportDeArrow=true` on workers that archive YouTube media. Alternative titles and thumbnails are stored separately from the originals in each archive’s metadata sidecar. Enable **Use archived DeArrow titles and thumbnails** under **Settings → Discovery and browsing** to display them. Browsing reads the local archive.

Existing search documents use the prior ingest timestamp until they are reindexed. The Shorts library uses archived video dimensions and includes portrait videos up to three minutes. Recommendations rank up to 500 recent archived videos using the selected signals.

### Example personalized homepage

| Section | Content |
|---|---|
| Continue Watching | Existing partially watched media |
| Scheduled for Today | Personal viewing schedule |
| New from Your Channels | Newly archived content from followed creators |
| Recently Archived | All newly available media |
| Recommended for You | Local recommendations |
| Watch Later | Previously saved videos |
| Recently Bookmarked | Saved timestamps |
| Favorite Channels | Frequently watched or pinned creators |

Each section could be independently enabled, disabled and reordered.

**Sources:** [YT Zero Feed](https://github.com/Pelski/ytzero/blob/main/ui/src/pages/FeedPage.tsx) · [Recommendations](https://github.com/Pelski/ytzero/blob/main/ui/src/pages/RecommendationsPage.tsx) · [Settings](https://github.com/Pelski/ytzero/blob/main/wiki/Settings.md) · [FrostStream Home](https://github.com/micah686/FrostStream/blob/main/src/Frontend/src/routes/%2Bpage.svelte)

---

# 3. Video and audio playback

FrostStream already has a substantial player implementation, including Video.js, captions, chapter navigation, focus mode, casting, autoplay, repeat, shuffle, playlist playback and archived chat replay.

The following would expand that experience.

| ID | Feature | Status | Priority | Recommended FrostStream behavior | Implemented |
|---|---|---|---|---|---|
| PLY-01 | Session playback queue | New | 🟢 | Temporary queue independent of saved playlists. | ✅ |
| PLY-02 | Play next | New | 🟢 | Insert a video immediately after the currently playing item. | ✅ |
| PLY-03 | Continue from originating list | Extend | 🟢 | Continue playback from search results, history, liked videos, channels or filtered library views. | ❌ |
| PLY-04 | Playback direction | Extend | 🟡 | Continue through a list in forward or reverse order. | ✅ |
| PLY-05 | Up Next countdown | Extend | 🟢 | Show the upcoming video with a countdown, cancel, skip and play-now controls. | ✅ |
| PLY-06 | Confirm before continuing | Extend | 🟡 | Require confirmation before automatically advancing. | ✅ |
| PLY-07 | Global default playback speed | Extend | 🟢 | Remember the user's preferred playback speed across videos. | Yes, handled by Video.js |
| PLY-08 | Per-channel playback speed | New | 🟢 | Automatically apply a different playback speed for selected creators. | Yes, handled by Video.js |
| PLY-09 | Custom playback speed values | Extend | 🟡 | Allow users to define values such as 1.15×, 1.35× and 2.25×. | Yes, handled by Video.js |
| PLY-10 | Configurable keyboard shortcuts | Extend | 🟢 | Rebind player controls and provide a shortcut reference. | ❌ |
| PLY-11 | Configurable seek intervals | Extend | 🟡 | Configure forward and backward seeking independently. | ❌ |
| PLY-12 | SponsorBlock playback integration | Extend | 🟢 | Store segment information during archival and optionally skip segments during playback. | ✅ |
| PLY-13 | Timeline segment markers | Extend | 🟢 | Display chapter boundaries and SponsorBlock segments directly on the seek bar. | ✅ |
| PLY-14 | Audio-only playback mode | Adapt | 🟢 | Switch archived video to a compact audio player using locally stored audio or a server-generated audio rendition. | ❌ |
| PLY-15 | Media Session integration | Extend | 🟢 | Support browser and OS-level playback controls, metadata and artwork where supported. | ❌ |
| PLY-16 | Video frame capture | New | 🟢 | Capture the current video frame and download it as an image. | ❌ |
| PLY-17 | Screenshot preferences | New | 🟡 | Configure image format, filename and capture behavior. | ❌ |
| PLY-18 | Transcript viewer | Extend | 🟢 | Display archived caption tracks as a readable transcript with copy and download actions. | ✅ |
| PLY-19 | Preferred subtitle language | Extend | 🟢 | Automatically select a preferred subtitle language when available. | ✅ |
| PLY-20 | Preferred audio language | Extend | 🟢 | Automatically select an available preferred audio track. | ✅ |
| PLY-21 | Subtitle appearance preferences | Extend | 🟡 | Configure font, size, colors, background and positioning. | ✅ |
| PLY-22 | Refresh available subtitles | Extend | 🟡 | Reload tracks after additional subtitle files are imported or downloaded. | ❌ |
| PLY-23 | Automatic landscape fullscreen | New | 🟡 | Optionally enter fullscreen when a mobile browser rotates to landscape, subject to browser support. | ❌ |
| PLY-24 | Vertical Shorts player | New | 🟡 | Swipe or use keyboard controls to navigate archived vertical videos. | ✅ |
| PLY-25 | Timestamp sharing controls | Extend | 🟢 | Copy a FrostStream link containing the current playback position through an explicit UI action. | ✅ |
| PLY-26 | Private viewing mode | New | 🟢 | Temporarily disable history, progress and viewing analytics for the current browser tab. | ✅ |

YT Zero documents session-aware playback, per-channel speeds, list continuation, SponsorBlock, mobile fullscreen and local playback controls. [GitHub](https://github.com/Pelski/ytzero?utm_source=chatgpt.com)

### Particularly useful implementation considerations

**SponsorBlock**

Video.js reads SponsorBlock ranges captured during archival and applies the category behavior selected under **Settings → Playback**. New downloads capture markers by default. Archives that already contain standard SponsorBlock chapter markers can use those markers directly.

- Preserve the original archived media.
- Store segment start and end positions.
- Support Skip, Show marker and Ignore per category.
- Allow users to temporarily undo a skip.
- Track time saved locally.

**Audio-only playback**

This would be especially useful for archived podcasts, interviews, music and long-form videos.

- Use an existing audio file where available.
- Support audio extraction or an audio-only rendition.
- Preserve the current position when switching modes.
- Continue through the current queue.
- Avoid any dependency on the original media provider.

**Transcript viewer**

YT Zero provides a transcript dialog with copying and downloading. FrostStream could extend this further by leveraging its existing subtitle search infrastructure to provide clickable timestamps and synchronized highlighting.

**Sources:** [YT Zero LocalPlayer](https://github.com/Pelski/ytzero/blob/main/ui/src/components/LocalPlayer.tsx) · [TranscriptDialog](https://github.com/Pelski/ytzero/blob/main/ui/src/components/TranscriptDialog.tsx) · [UpNextOverlay](https://github.com/Pelski/ytzero/blob/main/ui/src/components/UpNextOverlay.tsx) · [FrostStream Watch Page](https://github.com/micah686/FrostStream/blob/main/src/Frontend/src/routes/watch/%5BmediaGuid%5D/%2Bpage.svelte)

---

# 4. Archival automation and storage management

FrostStream already has creator monitoring, recurring schedules, incremental scans, configurable download presets, background jobs and storage management.

YT Zero has some useful higher-level automation capabilities that could complement those systems.

| ID | Feature | Status | Priority | Recommended FrostStream behavior | Implemented |
|---|---|---|---|---|---|
| ARC-01 | Visual download rule builder | Extend | 🟢 | Build automated archival rules using channels, playlists, phrases, duration and media type. | ✅ |
| ARC-02 | Download rule preview | New | 🟢 | Show matching items and estimated impact before enabling a rule. | ✅ |
| ARC-03 | Required and excluded phrases | Extend | 🟢 | Expand existing ignored-keyword behavior into configurable positive and negative matching. | ✅ |
| ARC-04 | Date-based download rules | Extend | 🟢 | Restrict automatic archival to content within a specified publication window. | ✅ |
| ARC-05 | Channel-specific calendar schedules | Extend | 🟢 | Schedule additional creator checks on selected weekdays and times alongside existing interval-based scans. | ✅ |
| ARC-06 | Download deletion suppression | Extend | 🟢 | Remember intentionally removed media so future automated scans do not immediately download it again. | ✅ |
| ARC-07 | Removed media management | New | 🟢 | Review and clear suppression records individually or in bulk. | ✅ |
| ARC-08 | Configurable retention policies | Adapt | 🟡 | Optionally remove temporary or explicitly retention-managed media after a configured period. | ✅ |
| ARC-09 | Storage capacity policies | Adapt | 🟢 | Define storage thresholds, warnings and configurable behavior when nearing capacity. | ✅ |
| ARC-10 | Protected media | New | 🟢 | Explicitly protect selected media against automated retention actions. | ✅ |
| ARC-11 | Subtitle-only retrieval | Extend | 🟢 | Retrieve missing subtitle tracks without downloading the entire video again. | ✅ |
| ARC-12 | Folder-backed local channels | Adapt | 🟢 | Register an existing media directory as a channel and rescan it without copying its files. | ❌ |
| ARC-13 | Bulk subscription import | New | 🟢 | Import creator URLs from Google Takeout, NewPipe JSON or OPML exports. | ❌ |
| ARC-14 | Historical playlist import | New | 🟡 | Import exported playlists and map entries to matching archived videos. | ❌ |
| ARC-15 | Historical watch-state import | New | 🟡 | Import historical viewing activity and associate it with existing archived content. | ❌ |
| ARC-16 | Adaptive creator checks | Extend | 🟡 | Optionally adjust scan frequency based on upload activity. | ✅ |

YT Zero's download integration includes previewable rules, retention policies, storage caps, protected downloads and subtitle retrieval. Its import system also supports subscriptions, playlists and historical viewing activity. [GitHub](https://github.com/Pelski/ytzero?utm_source=chatgpt.com)

### Retention policies require special consideration

I would give FrostStream more conservative defaults than YT Zero.

| Policy | Recommended default |
|---|---|
| Automatically remove watched videos | Disabled |
| Automatically expire archived videos | Disabled |
| Automatically remove oldest videos | Disabled |
| Warn when storage approaches capacity | Enabled |
| Pause new downloads when storage is full | Enabled |
| Protect manually archived media | Enabled |
| Preview affected files before cleanup | Enabled |
| Allow retention-managed collections | Explicit opt-in |

FrostStream's purpose makes accidental removal of archived media considerably more consequential.

### Folder-backed local channels

This is one feature I particularly like for FrostStream, given your existing import system and homelab use case.

For example, a user could register existing directories such as:

- `/mnt/media/conferences/`
- `/mnt/media/podcasts/`
- `/mnt/media/old-youtube-archive/`
- `/mnt/media/home-videos/`

FrostStream could index these files in place, associate them with a virtual channel, generate thumbnails and make them searchable.

Unlike an external streaming integration, FrostStream would retain direct access to the underlying media.

**Sources:** [YT Zero Download Integration](https://github.com/Pelski/ytzero/blob/main/wiki/YT-DLP-Integration.md) · [Download Automation](https://github.com/Pelski/ytzero/blob/main/ui/src/components/DownloadAutomation.tsx) · [Removed Downloads](https://github.com/Pelski/ytzero/blob/main/ui/src/components/RemovedDownloads.tsx) · [Takeout Import](https://github.com/Pelski/ytzero/blob/main/wiki/Importing-from-Google-Takeout.md)

---

# 5. Statistics and viewing insights

FrostStream already provides administrative statistics covering inventory, storage, downloads, media types and watch progress.

FrostStream's **Viewing insights** page covers personal viewing behavior, similar to YT Zero's **Pulse** feature. [GitHub](https://github.com/Pelski/ytzero?utm_source=chatgpt.com)

| ID | Feature | Status | Priority | Implemented |
|---|---|---|---|---|
| STA-01 | Personal viewing dashboard | Extend | 🟢 | ✅ |
| STA-02 | Actual time spent watching | Extend | 🟢 | ✅ |
| STA-03 | Viewing activity heatmap by weekday and hour | New | 🟢 | ✅ |
| STA-04 | Most-watched channels | Extend | 🟢 | ✅ |
| STA-05 | Most-watched videos | Extend | 🟢 | ✅ |
| STA-06 | Most-watched personal tags | New | 🟡 | ✅ |
| STA-07 | Viewing duration distribution | New | 🟡 | ✅ |
| STA-08 | Video completion rates | Extend | 🟢 | ✅ |
| STA-09 | Subscription engagement percentage | New | 🟡 | ✅ |
| STA-10 | Followed channels rarely watched | New | 🟡 | ✅ |
| STA-11 | Scheduled viewing completion rate | New | ⚪ | ✅ |
| STA-12 | Time saved through SponsorBlock | New | 🟡 | ✅ |
| STA-13 | Viewing trends over time | Extend | 🟢 | ✅ |
| STA-14 | Combined and individual user statistics | Extend | 🟡 | ✅ |

### Recommended separation

| Personal statistics | Administrative statistics |
|---|---|
| Time watched | Storage consumed |
| Videos completed | Total archived videos |
| Favorite channels | Total monitored creators |
| Viewing activity | Download throughput |
| Viewing habits | Failed jobs |
| Watch Later completion | Storage growth |
| SponsorBlock savings | Media format distribution |

Viewing insights measures active playback in the FrostStream web player from the time the feature is enabled. Private viewing is excluded. SponsorBlock savings count automatic and manual playback skips that are not undone. Scheduled and Watch Later completion use current collections and watch state. The Administration area provides combined and per-user reports through the management permission bundle.

**Sources:** [YT Zero Insights](https://github.com/Pelski/ytzero/blob/main/ui/src/pages/InsightsPage.tsx) · [FrostStream Statistics API](https://github.com/micah686/FrostStream/blob/main/src/Frontend/src/lib/api/statistics.ts) · [FrostStream Watch State](https://github.com/micah686/FrostStream/blob/main/src/Frontend/src/lib/api/watchState.ts)

---

# 6. Multi-user, household and sharing features

These would primarily benefit FrostStream Full. Some could also be applicable to Lite installations if its identity model expands in the future.

| ID | Feature | Status | Priority | Recommended FrostStream behavior | Implemented |
|---|---|---|---|---|---|
| USR-01 | Public video sharing | New | 🟢 | Generate optional, revocable links to individual archived videos. | ✅ |
| USR-02 | Public playlist sharing | New | 🟡 | Provide restricted read-only access to selected playlists. | ✅ |
| USR-03 | Public link management | New | 🟢 | Central management page for reviewing and revoking active links. | ✅ |
| USR-04 | Watch Together | New | 🟡 | Synchronized playback rooms for authorized users watching archived media. | ✅ |
| USR-05 | Watch Together chat | New | 🟡 | Room-specific chat separate from archived livestream chat. | ✅ |
| USR-06 | Child profiles | Extend | 🟡 | Restricted accounts with simplified navigation and approved content access. | ✅ |
| USR-07 | Daily viewing limits | New | ⚪ | Configurable viewing time allowances. | ✅ |
| USR-08 | Parental extension requests | New | ⚪ | Request and approve additional viewing time. | ✅ |
| USR-09 | Household settings PIN | New | ⚪ | Temporarily unlock restricted settings on shared devices. | ✅ |
| USR-10 | Active household viewing panel | New | 🟡 | See active playback sessions, current media and remaining limits where authorized. | ✅ |
| USR-11 | Personal interface localization | New | 🟡 | Select the application's interface language independently per user. | ✅ |
| USR-12 | Internal video recommendations | New | 🟡 | Allow one FrostStream user to recommend archived videos to another. | ✅ |

YT Zero includes optional sharing, child profiles, household restrictions and synchronized viewing rooms. [GitHub](https://github.com/Pelski/ytzero?utm_source=chatgpt.com)

### Watch Together

This would fit FrostStream particularly well because you already have the archived media, authentication infrastructure and real-time application capabilities.

A room could support:

- Host-controlled playback.
- Synchronized play, pause and seek.
- Playback-speed synchronization.
- Individual volume and subtitle preferences.
- Participant list.
- Text chat.
- Automatic correction of playback drift.

Every participant would receive their media directly from FrostStream.

### Public sharing

I would make this disabled by default and include expiration dates, revocation, optional passwords and separate permissions for playback and file downloads.

**Sources:** [YT Zero Watch Together](https://github.com/Pelski/ytzero/blob/main/docs/social-watch-together.md) · [Public Sharing](https://github.com/Pelski/ytzero/blob/main/wiki/Public-Sharing.md) · [Child Lock](https://github.com/Pelski/ytzero/blob/main/wiki/Child-Lock.md)

---

# 7. Administration and quality-of-life features

| ID | Feature | Status | Priority | Recommended FrostStream behavior | Implemented |
|---|---|---|---|---|---|
| ADM-01 | In-app notification center | Extend | 🟢 | Persistent notification history alongside existing notification providers. | ✅ |
| ADM-02 | Notification deep links | Extend | 🟢 | Navigate directly from an alert to the affected job, media or creator. | ✅ |
| ADM-03 | Unread notification count | New | 🟢 | Header bell with unread counter and mark-as-read controls. | ✅ |
| ADM-04 | Application log viewer | New | 🟢 | View application logs from the administration interface with pause and filtering controls. | ✅ |
| ADM-05 | Application update checker | Extend | 🟡 | Check for FrostStream releases independently of media-tool updates. | ✅ |
| ADM-06 | Integrated changelog | New | 🟡 | View release notes and changes since the installed version. | ✅ |
| ADM-07 | Cluster health overview | Extend | 🟢 | Consolidate service availability, workers and infrastructure status in the administration UI. | ✅ |
| ADM-08 | Configurable application branding | New | ⚪ | Customize instance title and logo. | ❌ |
| ADM-09 | User preference export/import | Adapt | 🟡 | Export personal organization and preference data separately from full database backups. | ✅ |
| ADM-10 | Initial onboarding experience | New | 🟢 | Guide new installations through adding creators, importing files and downloading their first video. | ✅ |

**Sources:** [YT Zero Notification Center](https://github.com/Pelski/ytzero/blob/main/ui/src/components/NotificationCenter.tsx) · [Settings](https://github.com/Pelski/ytzero/blob/main/wiki/Settings.md) · [Backup and Updates](https://github.com/Pelski/ytzero/blob/main/wiki/Backup-and-Updates.md)

---

# 8. UI and UX changes worth integrating

These are specifically interface improvements, tracked separately from the underlying capabilities.

I would retain FrostStream's existing SvelteKit and DaisyUI foundation, including its theme support and custom CSS functionality.

## 8.1. Navigation and customization

| ID | UI improvement | Priority | Suggested implementation | Implemented |
|---|---|---|---|---|
| UI-01 | Reorderable sidebar | 🟢 | Drag navigation entries into a preferred order. | ✅ |
| UI-02 | Hideable navigation entries | 🟢 | Move infrequently used destinations under More. | ✅ |
| UI-03 | Favorite channels in sidebar | 🟢 | Display selected creators with their avatars and unread counts. | ✅ |
| UI-04 | Collapsible navigation groups | 🟢 | Group personal library, discovery, downloads and administration. | ✅ |
| UI-05 | Configurable card density | 🟢 | Compact, Comfortable and Large layouts. | ✅ |
| UI-06 | Configurable watched appearance | 🟢 | Choose between dimming, checkmarks, hiding or normal presentation. | ✅ |
| UI-07 | Mobile navigation selector | 🟡 | Replace crowded settings navigation with a compact section selector on narrow screens. | ❌ |
| UI-08 | Customizable homepage sections | 🟢 | Enable, disable and reorder content shelves. | ❌ |

### Suggested navigation structure

| Main | Personal library | Management |
|---|---|---|
| Home | Watch Later | Download |
| Inbox | Scheduled | Creators |
| Library | Playlists | Jobs |
| Channels | Liked | Encoding |
| Discover | History | Administration |
| Shorts | Bookmarks | |
| | Notes | |
| | Dismissed | |
| | Insights | |

The additional destinations would make customizable navigation especially valuable.

---

## 8.2. Video cards and thumbnails

YT Zero places considerably more interaction directly on media cards.

| ID | UI improvement | Priority | Suggested implementation | Implemented |
|---|---|---|---|---|
| UI-09 | Thumbnail hover actions | 🟢 | Show Watch Later, Play Next, Bookmark and More controls on hover or keyboard focus. | ✅ |
| UI-10 | Local thumbnail video previews | 🟢 | Play a short muted preview generated from archived media after a hover delay. | ❌ |
| UI-11 | Quick playlist picker | 🟢 | Add or remove videos from multiple playlists without leaving the current page. | ✅ |
| UI-12 | Inline tag picker | 🟢 | Add, remove and create tags from the media card. | ❌ |
| UI-13 | Quick schedule menu | 🟢 | Schedule viewing using preset dates directly from the card. | ❌ |
| UI-14 | Original/alternative metadata toggle | 🟡 | Switch between original and alternative titles or thumbnails. | ❌ |
| UI-15 | Consistent watched indicators | 🟢 | Standardize progress bars and completed indicators across all media grids. | ✅ |
| UI-16 | Contextual dismissal action | 🟢 | Dismiss a video with a temporary undo notification. | ❌ |
| UI-17 | Action feedback | 🟢 | Provide immediate confirmation when adding to queues, scheduling or tagging. | ✅ |
| UI-18 | Format-specific cards | 🟡 | Use vertical thumbnails for Shorts and appropriate artwork for audio. | ❌ |
| UI-19 | Batch selection toolbar | 🟢 | Display contextual actions when multiple media cards are selected. | ❌ |

For **UI-10**, I would generate small preview files or storyboard sprites through FrostStream's media processing pipeline. This would avoid opening full-resolution media streams every time someone moves their mouse over a thumbnail.

**Sources:** [VideoCard](https://github.com/Pelski/ytzero/blob/main/ui/src/components/VideoCard.tsx) · [VideoCardHoverPreview](https://github.com/Pelski/ytzero/blob/main/ui/src/components/VideoCardHoverPreview.tsx) · [TagPickerMenu](https://github.com/Pelski/ytzero/blob/main/ui/src/components/TagPickerMenu.tsx) · [PlaylistPicker](https://github.com/Pelski/ytzero/blob/main/ui/src/components/PlaylistPicker.tsx)

---

## 8.3. Library and filtering

| ID | UI improvement | Priority | Suggested implementation | Implemented |
|---|---|---|---|---|
| UI-20 | Horizontal tag filter bar | 🟢 | Display selectable tag chips above the video grid. | ❌ |
| UI-21 | Visible active filters | 🟢 | Show removable filter chips and a Clear All action. | ❌ |
| UI-22 | Quick watched-state filtering | 🟢 | All, Unwatched, In Progress and Completed. | ❌ |
| UI-23 | Quick content-type filtering | 🟢 | Videos, Audio, Shorts and archived livestream recordings. | ❌ |
| UI-24 | Bulk action preview | 🟢 | Show item counts and example matches before applying rules or cleanup. | ❌ |
| UI-25 | Channel avatar strip | 🟡 | Quickly filter the current view by favorite or followed channels. | ❌ |
| UI-26 | Date-grouped media sections | 🟡 | Group items under Today, Yesterday, This Week and Earlier. | ❌ |
| UI-27 | Actionable empty states | 🟢 | Provide relevant actions when a library, playlist or inbox is empty. | ❌ |
| UI-28 | Context-sensitive restoration | 🟡 | Provide Restore actions when viewing dismissed content. | ❌ |

I would apply the same combination-filter philosophy you previously wanted for the FrostStream Jobs page.

Users should be able to combine filters, immediately see what is active and clear individual selections without navigating to Advanced Search.

---

## 8.4. Watch page and player

| ID | UI improvement | Priority | Suggested implementation | Implemented |
|---|---|---|---|---|
| UI-29 | Up Next overlay | 🟢 | Thumbnail, title, countdown, Play Now, Skip and Cancel. | ✅ |
| UI-30 | Session queue drawer | 🟢 | Reorder upcoming videos without interrupting playback. | ❌ |
| UI-31 | Dedicated transcript panel | 🟢 | Add Transcript alongside the existing chat and Up Next tabs. | ✅ |
| UI-32 | Dedicated bookmark panel | 🟢 | List timestamped bookmarks beside the player. | ✅ |
| UI-33 | Audio/video mode switch | 🟢 | Switch presentation while preserving playback position. | ❌ |
| UI-34 | Chapter timeline markers | 🟢 | Expose existing chapter information directly in the player. | ❌ |
| UI-35 | SponsorBlock timeline visualization | 🟢 | Distinguish segment categories using configurable colors. | ❌ |
| UI-36 | Screenshot button | 🟡 | Capture a frame directly from the player. | ❌ |
| UI-37 | Playback speed popover | 🟢 | Show available speeds and a Remember for this channel option. | ❌ |
| UI-38 | Keyboard shortcut reference | 🟢 | Open a shortcut overlay using `?`. | ❌ |
| UI-39 | Timestamp sharing dialog | 🟢 | Include a Start at checkbox with editable timestamp. | ✅ |
| UI-40 | Compact audio player | 🟢 | Show artwork, track metadata, progress and playback controls in a compact layout. | ❌ |

### Recommended watch page sidebar

FrostStream currently provides chat replay and Up Next functionality. I would expand this into a contextual tabbed sidebar.

| Tab | Purpose |
|---|---|
| Up Next | Existing related videos |
| Queue | Temporary playback queue |
| Chat | Existing archived chat replay |
| Transcript | Searchable timestamped captions |
| Chapters | Chapter navigation |
| Bookmarks | Personal timestamped bookmarks |
| Playlist | Current playlist contents |

Only display tabs that are applicable to the current media and playback context.

---

## 8.5. Settings and administration

YT Zero uses a categorized settings interface with persistent navigation on larger screens and a more compact selector on smaller screens.

| ID | UI improvement | Priority | Implemented |
|---|---|---|---|
| UI-41 | Categorized settings navigation | 🟢 | ❌ |
| UI-42 | Dedicated playback preferences page | 🟢 | ❌ |
| UI-43 | Dedicated subtitle preferences page | 🟢 | ❌ |
| UI-44 | Dedicated navigation customization page | 🟢 | ❌ |
| UI-45 | Dedicated privacy preferences page | 🟢 | ❌ |
| UI-46 | Visual rules editor | 🟢 | ❌ |
| UI-47 | Rule matching preview with counts | 🟢 | ❌ |
| UI-48 | Header notification dropdown | 🟢 | ❌ |
| UI-49 | Integrated release notes viewer | 🟡 | ❌ |
| UI-50 | Live log viewer with pause and auto-scroll | 🟢 | ❌ |
| UI-51 | First-run setup checklist | 🟢 | ❌ |
| UI-52 | Permission-aware settings visibility | 🟡 | ❌ |

### Suggested profile settings organization

| Category | Pages |
|---|---|
| Account | Profile, Sessions, Privacy |
| Appearance | Themes, Custom CSS, Card Density |
| Navigation | Sidebar, Homepage, Favorite Channels |
| Playback | Player, Audio, Shortcuts, SponsorBlock |
| Subtitles | Language, Appearance, Accessibility |
| Library | Tags, Rules, Visibility, Watch Later |
| Downloads | Configuration Sets, Option Presets, Cookies |
| Notifications | Providers, Preferences, History |
| Personal Data | Export, Import, Viewing History |

This would help accommodate the additional features without producing an excessively long settings navigation menu.

---

# 9. Features FrostStream already has

I would avoid creating separate implementation tickets for the following unless you want to enhance their existing behavior.

| Capability | FrostStream status |
|---|---|
| Watch history | Implemented |
| Resume playback | Implemented |
| Continue Watching | Implemented |
| Mark watched/unwatched | Implemented at API level |
| Liked videos | Implemented |
| Personal playlists | Implemented |
| Playlist ordering | Implemented |
| Personal notes | Implemented |
| Chapter navigation | Implemented |
| Subtitle playback | Implemented |
| Subtitle searching | Implemented |
| Comment searching | Implemented |
| Advanced search builder | Implemented |
| Similar media search | Implemented |
| Search suggestions | Implemented |
| Theater-style viewing | Implemented through focus mode |
| Autoplay | Implemented |
| Repeat and shuffle | Implemented |
| Archived chat replay | Implemented |
| Creator monitoring | Implemented |
| Incremental and full creator scans | Implemented |
| Download configurations | Implemented |
| Download scheduling | Implemented |
| Download and encoding queues | Implemented |
| Local media import | Implemented |
| Notification providers | Implemented |
| Media-tool updates | Implemented |
| Administrative statistics | Implemented |
| Themes and custom CSS | Implemented |
| Backup and recovery infrastructure | Implemented |
| Multi-user access controls | Implemented in Full |

These findings are based on the repository implementation. I did not execute either application, so this establishes the presence of functionality in source rather than confirming every runtime behavior.

---

# 10. Areas where FrostStream is already stronger

FrostStream has several capabilities that I would preserve as differentiators.

| Area | FrostStream advantage |
|---|---|
| Platform support | Broad yt-dlp-compatible archival architecture |
| Deployment | Separate Lite and Full compositions |
| Distributed processing | Dedicated workers, durable messaging and background processing |
| Storage | Multiple storage backends and media versions |
| Encoding | Dedicated rendition and encoding infrastructure |
| Search | Advanced technical metadata, captions, comments and similarity searching |
| Livestream preservation | Archived chat replay |
| Metadata | Detailed technical media and stream information |
| Personal annotations | Notes for videos, channels and playlists |
| Recovery | Dedicated backup, restoration and readiness systems |
| Job management | Detailed workflow stages, collections and administrative controls |
| Authorization | Fine-grained access-control architecture |
| Appearance | DaisyUI theme selection and custom CSS |

The aim should be to bring YT Zero's more refined personal viewing and organization capabilities into FrostStream while retaining these strengths.

---

# 11. My recommended implementation priorities

If I were selecting features for FrostStream's roadmap, I would group them into the following releases.

## Phase 1 — Everyday viewing experience

High user benefit with relatively limited architectural disruption.

| Feature | IDs | Implemented |
|---|---|---|
| Watch Later | LIB-01 | ✅ |
| Timestamped bookmarks | LIB-15, LIB-16 | ✅ |
| Session queue and Play Next | PLY-01, PLY-02 | ✅ |
| Up Next improvements | PLY-05, PLY-06, UI-29 | ✅ |
| Playback speed preferences | PLY-07–09 | Already handled by Video.js |
| Transcript viewer | PLY-18, UI-31 | ✅ |
| Timestamp sharing | PLY-25, UI-39 | ✅ |
| Private viewing | PLY-26 | ✅ |
| Video card improvements | UI-09, UI-11, UI-15, UI-17 | ✅ |
| Card density and watched appearance | UI-05, UI-06 | ✅ |

## Phase 2 — Personal library organization

The foundation for more sophisticated discovery and automation.

| Feature | IDs | Implemented |
|---|---|---|
| Personal and inherited tags | LIB-03–06 | ✅ |
| Automatic tagging | LIB-07 | ✅ |
| Smart playlists | LIB-08 | ✅ |
| Scheduled watching | LIB-02 | ✅ |
| Pin videos | LIB-09 | ✅ |
| Dismiss, restore, and bulk cleanup | LIB-10–12 | ✅ |
| Personal playlist icons and colors | LIB-14 | ✅ |
| Personal visibility rules | LIB-17 | ✅ |
| Personal subscriptions | LIB-18 | ✅ |
| Personalized inbox | DSC-01–05 | ✅ |
| Library filters | UI-20–24 | ❌ |
| Customizable navigation | UI-01–04, UI-08 | ❌ |

## Phase 3 — Advanced playback

| Feature | IDs | Implemented |
|---|---|---|
| List-aware continuation | PLY-03, PLY-04 | ✅ |
| Keyboard customization | PLY-10, PLY-11 | ✅ |
| Non-destructive SponsorBlock | PLY-12, PLY-13 | ✅ |
| Audio-only playback | PLY-14, PLY-15 | ✅ |
| Screenshots | PLY-16, PLY-17 | ✅ |
| Audio and subtitle preferences | PLY-19–22 | ✅ |
| Enhanced playback sidebar | UI-30–35 | ✅ |
| Thumbnail previews | UI-10 | ✅ |

## Phase 4 — Archival intelligence

| Feature | IDs | Implemented |
|---|---|---|
| Visual archival rules | ARC-01–04 | ✅ |
| Creator scheduling enhancements | ARC-05, ARC-16 | ✅ |
| Download suppression | ARC-06, ARC-07 | ✅ |
| Storage safeguards | ARC-09, ARC-10 | ✅ |
| Subtitle-only retrieval | ARC-11 | ✅ |
| Folder-backed channels | ARC-12 | ✅ |
| Subscription and history import | ARC-13–15 | ✅ |
| Notification center | ADM-01–03 | ✅ |

## Phase 5 — Discovery and analytics

| Feature | IDs | Implemented |
|---|---|---|
| Local recommendations | DSC-06, DSC-07 | ✅ |
| Personal viewing insights | STA-01–10, STA-13 | ✅ |
| Alternative metadata | DSC-11 | ✅ |
| Short-form media experience | DSC-08, DSC-09, PLY-24 | Implemented · DSC-08–09 and PLY-24 |
| Administration improvements | ADM-04–07 | ✅ |

## Phase 6 — Optional multi-user capabilities

| Feature | IDs | Implemented |
|---|---|---|
| Public sharing | USR-01–03 | ✅ |
| Watch Together | USR-04, USR-05 | ✅ |
| Household controls | USR-06–10 | ✅ |
| Localization | USR-11 | ✅ |
| Internal recommendations | USR-12 | ✅ |

---

# 12. Features I would prioritize most

If you wanted to narrow everything down to **15 particularly worthwhile additions**, these would be my choices.

| Rank | Feature | IDs | Estimated complexity |
|---:|---|---|---|
| 1 | Personal tags and inheritance | LIB-03–06 | Medium |
| 2 | Smart playlists | LIB-08 | Medium–High |
| 3 | Watch Later and scheduling | LIB-01–02 | Medium |
| 4 | Timestamped bookmarks | LIB-15–16 | Medium |
| 5 | Session playback queue | PLY-01–02 | Medium |
| 6 | Transcript viewer | PLY-18 | Low–Medium |
| 7 | Visual archival rules with previews | ARC-01–04 | High |
| 8 | Personalized inbox | LIB-18, DSC-01 | Medium–High |
| 9 | Audio-only playback | PLY-14–15 | Medium–High |
| 10 | Non-destructive SponsorBlock | PLY-12–13 | Medium |
| 11 | Configurable playback preferences | PLY-07–11 | Low–Medium |
| 12 | Personal viewing analytics | STA-01–08 | Medium–High |
| 13 | Customizable navigation and card density | UI-01–06 | Low–Medium |
| 14 | Folder-backed local channels | ARC-12 | High |
| 15 | In-app notification center | ADM-01–03 | Medium |

Complexity estimates are relative engineering assessments, assuming reuse of FrostStream's existing infrastructure.

**My strongest recommendation is to design the personal tagging, smart playlist, filtering and archival rule systems together.** They could share a common metadata matching framework while maintaining separate actions, permissions and scopes. That would also provide a foundation for personalized recommendations, automatic collections and future library management features without implementing several independent rule engines.
