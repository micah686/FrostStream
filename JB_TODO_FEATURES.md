# YT Zero vs. FrostStream

I compared [YT Zero](https://github.com/Pelski/ytzero), its [feature documentation](https://github.com/Pelski/ytzero/wiki/Features), and your local FrostStream source code at commit `94db70e3`.

I identified **21 feature additions and 9 UI improvements** worth considering.

I've also saved the comparison as a Markdown checklist in your repository so we can use it for implementation planning later.

**[Open the full comparison checklist](src/docs/ytzero-comparison.md)**

Everything below respects your requirements. Playback remains entirely within FrostStream's existing media archive, and all functionality remains web-based.

---

# 1. Library management and organization

This is where I think YT Zero has the most valuable ideas for FrostStream.

| ID | Feature | Description | Priority |
|---|---|---|---|
| F01 | Personal inbox | Follow existing archived channels and see their newly added videos in a personalized feed. | High |
| F02 | Dismiss and restore | Remove unwanted videos from your personal feed without deleting media or marking it watched. | High |
| F03 | Scheduled Watch Later | Schedule videos for today, tonight, tomorrow, tomorrow evening or the weekend. | High |
| F04 | Bulk library actions | Preview and bulk-dismiss or mark videos watched by date, channel, tag or visibility. | High |
| F05 | Personal tags | Assign custom tags to videos and channels, with automatic inheritance from channels. | High |
| F06 | Automatic filtering rules | Automatically tag, hide or retain videos based on their title, description or channel. | High |
| F07 | Smart playlists | Automatically populate playlists using configurable matching rules. | High |

### Particularly useful additions

**Personal tags and inheritance**

For example, you could organize your library like this.

```text
Technology
├── Hardware
├── Software Development
└── Linux

Entertainment
├── Comedy
├── Gaming
└── Documentaries
```

Assigning a tag to a channel would automatically apply it to that channel's videos. Individual videos could have additional personal tags.

These would remain separate from the original media metadata.

**Automatic filtering rules**

Potential rules could include the following.

| Condition | Action |
|---|---|
| Title contains `Tutorial` | Apply the Tutorials tag |
| Title contains `Podcast` | Add to the Podcasts playlist |
| Title contains `Trailer` | Dismiss from personal inbox |
| Channel is a selected creator | Apply the Programming tag |
| Description contains `Conference` | Add to the Conferences playlist |

These rules would operate on locally available media. They would have no effect on downloading or deleting files.

Source: [YT Zero features — tags, filtering and playlists](https://github.com/Pelski/ytzero/wiki/Features)

---

# 2. Playback and viewing experience

FrostStream already has a substantial player implementation. These features would extend its existing capabilities.

| ID | Feature | Description | Priority |
|---|---|---|---|
| F08 | Context-aware autoplay | Continue watching from the list that opened the video, including history, likes and filtered library results. Support reverse order and confirmation before continuing. | High |
| F09 | Incognito mode | Disable watch history, progress updates and personal analytics for the current browser tab. | High |
| F10 | Per-channel playback speed | Remember global playback speed preferences and allow channel-specific overrides and custom speeds. | High |
| F11 | Playback preferences | Remember preferred caption language, audio language, quality and subtitle visibility. Allow rescanning subtitle files. | High |
| F12 | Audio-only mode | Switch between video and an existing local audio rendition without losing position, with browser media controls. | Medium |
| F13 | Automatic segment skipping | Automatically skip configured segments such as intros, sponsorships and credits using stored timestamps. | Medium |

### F08 — Context-aware autoplay

Your existing implementation handles playlists, shuffle and Up Next.

YT Zero extends this concept to the originating list.

For example, if you search for a particular subject, sort the results oldest first and open the third video, playback can continue with the fourth video from those same results.

Possible controls could include:

- Autoplay next
- Ask before playing next
- Stop after current video
- Play forward
- Play in reverse

### F13 — Automatic segment skipping

YT Zero uses SponsorBlock for this functionality.

For FrostStream, I would consider supporting locally stored segment metadata with configurable behavior.

| Segment | Possible behavior |
|---|---|
| Introduction | Automatically skip |
| Sponsorship | Automatically skip |
| Credits | Show skip button |
| Interaction reminder | Automatically skip |
| Recap | Show skip button |

This would require segment information to be stored or imported. Playback would continue to use the archived media file exclusively.

Source: [YT Zero playback features](https://github.com/Pelski/ytzero/wiki/Features)

---

# 3. Statistics, privacy and sharing

| ID | Feature | Description | Priority |
|---|---|---|---|
| F14 | Personal viewing analytics | Detailed viewing habits, actual time watched, favorite creators, viewing frequency and activity heatmaps. | High |
| F15 | Public sharing links | Optional read-only guest links for individual archived videos and playlists. | Medium |

### F14 — Personal viewing analytics

YT Zero calls this feature **Pulse**.

FrostStream already has statistics for inventory, storage and watch progress. YT Zero provides additional insight into how people actually consume their media.

Potential statistics include:

- Actual time spent watching.
- Most watched channels.
- Most watched tags.
- Most frequently replayed videos.
- Viewing activity by hour and weekday.
- Daily, weekly and monthly viewing trends.
- Typical video duration.
- Channels followed but rarely watched.
- Scheduled videos that were actually watched.
- Time saved by automatically skipping segments.

A particularly useful visualization would be a viewing activity heatmap, similar to a GitHub contribution graph.

This would require tracking actual playback activity because saved playback position alone cannot accurately represent total viewing time.

### F15 — Public sharing

This could be useful for sharing an archived video with someone who does not have a FrostStream account.

I would recommend keeping it disabled by default and supporting:

- Individual video sharing.
- Playlist sharing.
- Expiring links.
- Revocable links.
- Optional download permissions.
- A restricted, read-only viewing page.

Expiration and granular permissions are additional recommendations for FrostStream.

Source: [YT Zero project overview — Pulse and public sharing](https://github.com/Pelski/ytzero#features)

---

# 4. Household and user management

These would be particularly relevant to FrostStream Full and household installations.

| ID | Feature | Description | Priority |
|---|---|---|---|
| F16 | Household settings lock | PIN-protect sensitive settings on shared devices while allowing personal organization. | Low |
| F17 | Child profiles and parental controls | Restrict accessible channels, enforce viewing budgets and provide guardian management controls. | Medium |

YT Zero's parental controls include:

- Daily viewing limits.
- Parent-approved additional viewing time.
- Restrictions to approved channels.
- Short-form video restrictions.
- Restricted settings.
- Current viewing activity.
- Remaining viewing allowance.
- Immediate playback termination.
- Parent-controlled unlocking.

These could build upon FrostStream's existing access-control architecture.

Source: [YT Zero household features](https://github.com/Pelski/ytzero/wiki/Features)

---

# 5. Administration and maintenance

| ID | Feature | Description | Priority |
|---|---|---|---|
| F18 | Folder-backed channels | Permanently associate an existing server directory with a channel and rescan it when its contents change. | Medium |
| F19 | Interface localization | Support multiple interface languages with individual user preferences. | Medium |
| F20 | Live application logs | View backend application logs directly in the administrator interface, with pausable automatic scrolling. | High |
| F21 | Changelog and update notifications | Display release notes and optionally check for newer FrostStream releases. | Medium |

### F18 — Folder-backed channels

FrostStream already has an extensive import wizard. The interesting distinction here is maintaining a persistent association between a directory and a channel.

For example:

```text
/media/archive/
├── Family Videos/
├── Programming Courses/
├── Conference Recordings/
└── Documentaries/
```

Each directory could become a channel within FrostStream, with an administrator able to rescan it whenever files are added or removed.

### F20 — Live application logs

This could complement your existing Jobs, Workers and administration pages.

I would consider providing:

- Log severity filtering.
- Service filtering.
- Text search.
- Pause and resume.
- Automatic scrolling.
- Downloadable diagnostic logs.
- Sensitive-value redaction.

The additional filtering and diagnostic controls are my recommendations for FrostStream.

Source: [YT Zero administration features](https://github.com/Pelski/ytzero/wiki/Features)

---

# 6. UI improvements worth integrating

These are separated from the functional features so that you can select them independently.

| ID | UI improvement | Proposed FrostStream integration | Priority |
|---|---|---|---|
| U01 | Video card quick actions | Add Watch Later scheduling, dismissal and immediate Undo directly on video cards. | High |
| U02 | Theater mode | Provide a wider, distraction-free player layout without entering fullscreen. | High |
| U03 | Timestamp sharing and frame capture | Add Copy link at current time and Save current frame controls. | High |
| U04 | Configurable grid density | Allow users to choose compact, standard or spacious video cards. | High |
| U05 | Customizable sidebar | Allow users to reorder and hide navigation items and assign playlist icons. | High |
| U06 | Channel search suggestions | Show matching channels directly in global search suggestions. | Medium |
| U07 | Landscape fullscreen | Optionally enter fullscreen when a mobile device rotates into landscape orientation. | Medium |
| U08 | Vertical video interface | Dedicated archived short-form video grid with a swipeable vertical player. | Low |
| U09 | Alternative titles and thumbnails | Toggle between locally customized titles or thumbnails and the preserved originals. | Medium |

## U01 — Video card quick actions

A potential layout for FrostStream:

```text
┌────────────────────────────────────┐
│                            [Clock] │
│                               [⋮]  │
│                                    │
│            Thumbnail               │
│                             24:36  │
├━━━━━━━━━━━━━━━━━───────────────────┤
│ Video title                        │
│ Channel name                       │
│ 2 days ago · 12K views             │
└────────────────────────────────────┘
```

Selecting the clock could open a menu containing:

- Today
- Tonight
- Tomorrow
- Tomorrow evening
- Weekend
- Custom date

A separate overflow menu could contain playlist, tag, watched and dismissal actions.

## U02 — Theater mode

Your current focus mode is tied to chat replay availability.

A general-purpose theater mode would be useful for every video.

**Standard layout**

```text
┌───────────────────────┬───────────┐
│                       │  Up Next  │
│        Player         │           │
│                       │   Chat    │
├───────────────────────┤           │
│ Title and actions     │           │
│ Description           │           │
└───────────────────────┴───────────┘
```

**Theater layout**

```text
┌───────────────────────────────────┐
│                                   │
│                                   │
│              Player               │
│                                   │
│                                   │
├───────────────────────┬───────────┤
│ Title and actions     │  Up Next  │
│ Description           │   Chat    │
└───────────────────────┴───────────┘
```

## U04 — Configurable grid density

This would fit nicely into your existing Appearance settings.

| Setting | Example cards per row on desktop |
|---|---:|
| Compact | 7 |
| Standard | 5 |
| Comfortable | 4 |
| Large | 3 |

The actual number would remain responsive to available screen width.

## U05 — Customizable sidebar

Allow viewers to:

- Reorder navigation entries.
- Hide unused sections.
- Pin frequently used playlists.
- Assign playlist icons.
- Collapse less-used sections under More.
- Restore the default layout.

## U09 — Alternative titles and thumbnails

YT Zero uses DeArrow to obtain replacement titles and thumbnails.

For FrostStream, I would adapt this into a local metadata feature.

Users could switch between:

- Original title and thumbnail.
- Administrator-curated title and thumbnail.

This would preserve original archival metadata while allowing a cleaner browsing experience.

Source: [YT Zero UI and display features](https://github.com/Pelski/ytzero/wiki/Features)

---

# 7. Features FrostStream already has

I excluded these from the missing-feature list after reviewing your implementation.

| Existing capability | FrostStream implementation |
|---|---|
| Watch history | Library history and watch-state API |
| Resume playback | Saved playback position |
| Watched/unwatched status | Watch page controls |
| Liked videos | Library likes |
| Personal playlists | User playlist management |
| Autoplay, shuffle and repeat | Existing player controls |
| Search suggestions | Global search |
| Comments | Watch page |
| Chat replay | Dedicated chat replay panel |
| Audio generation | Channel audio renditions |
| Appearance customization | Themes and custom CSS |
| Media imports | Administrative import wizard |
| Background jobs | Jobs and worker management |
| Statistics | Administrative statistics and library overview |
| Casting | Existing casting controls |

Some proposed features extend these capabilities.

---

# 8. Explicitly excluded features

Based on your requirements, I have excluded:

- External provider streaming.
- Embedded YouTube playback.
- Live and upcoming stream feeds.
- External subscription feeds.
- External search providers.
- YouTube community posts.
- Native applications.
- Browser companion extensions.
- TubeArchivist integration.
- Plex and Jellyfin integration.
- Other external media library integrations.
- On-demand playback of unarchived content.

---

# 9. My recommended selection

If I were prioritizing FrostStream's development, I would group these into the following implementation phases.

| Phase | Focus | Feature IDs |
|---|---|---|
| **1** | Everyday viewing improvements | U02, U03, U04, F08, F09, F10 |
| **2** | Personal library management | F01, F02, F03, F04, U01 |
| **3** | Advanced organization | F05, F06, F07, U05, U06 |
| **4** | Playback enhancements | F11, F12, F13, U07 |
| **5** | Analytics and administration | F14, F20, F21 |
| **6** | Additional customization | F18, F19, U08, U09 |
| **7** | Sharing and household controls | F15, F16, F17 |

**My strongest recommendation is the combination of personal tags, smart playlists, scheduled Watch Later and a personal inbox.** Together, they would give FrostStream substantially better tools for navigating a large archive while preserving its existing purpose.

---

The [saved Markdown checklist](src/docs/ytzero-comparison.md) contains all 30 items with their corresponding IDs, ready for selection when you want to generate an implementation plan.

This comparison is based on YT Zero's published documentation and a static review of FrostStream's source code. I did not run either application. No application code was modified.