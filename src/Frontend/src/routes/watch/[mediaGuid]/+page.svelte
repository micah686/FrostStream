<script lang="ts">
  import { channelDisplayName, personalFilter } from '#lib/personalLibrary.svelte.js';
  import VideoActions from '#lib/components/personalLibrary/VideoActions.svelte';
  import { ViewingActivity } from '#lib/viewingActivity.js';
  import ScheduleViewing from '#lib/components/watch/ScheduleViewing.svelte';
  import VideoBookmarks from '#lib/components/personalLibrary/VideoBookmarks.svelte';
  import TargetTags from '#lib/components/tags/TargetTags.svelte';
  import { requiresLogin } from '#lib/frontendAccess.js';
  import { page } from '$app/state';
  import { tick, untrack } from 'svelte';
  import { beforeNavigate, goto } from '$app/navigation';
  import { browser } from '$app/env';
  import {
    ChevronDown,
    ChevronUp,
    CircleAlert,
    CircleCheck,
    Ellipsis,
    Eye,
    EyeOff,
    Headphones,
    Heart,
    Link2,
    ListVideo,
    Pencil,
    Search,
    ThumbsDown,
    ThumbsUp,
    Video
  } from '@lucide/svelte';
  import VideoJs10Player, { type TextTrackSource } from '#lib/components/players/VideoJs10Player.svelte';
  import VideoJs10AudioPlayer from '#lib/components/players/VideoJs10AudioPlayer.svelte';
  import Transcript from '#lib/components/watch/Transcript.svelte';
  import { playbackDefaults, readPlaybackPreferences } from '#lib/playbackPreferences.js';
  import type { TimelineSegment } from '#lib/components/players/playbackControls.js';
  import CastDropdown from '#lib/components/players/CastDropdown.svelte';
  import SaveToPlaylistButton from '#lib/components/SaveToPlaylistButton.svelte';
  import PlaylistPanel from '#lib/components/PlaylistPanel.svelte';
  import ChatReplayPanel from '#lib/components/chat/ChatReplayPanel.svelte';
  import TargetNotePanel from '#lib/components/TargetNotePanel.svelte';
  import WatchComment from '#lib/components/watch/WatchComment.svelte';
  import {
    getWatchState,
    markUnwatched,
    markWatched,
    updateWatchState,
    type WatchState
  } from '#lib/api/watchState.js';
  import { getLikeState, likeMedia, unlikeMedia, type MediaLikeState } from '#lib/api/mediaLikes.js';
  import { getMetadataVersions, type MetadataVersion } from '#lib/api/metadata.js';
  import { listCaptionTracks, type CaptionTrack } from '#lib/api/captions.js';
  import {
    accentFor,
    formatCount,
    formatDuration,
    formatRelativeDate,
    formatViews,
    initialsFor
  } from '#lib/media.js';

  interface Series {
    seriesName: string;
    seasonCount?: number | null;
    seasonNumber: number;
    seasonName?: string | null;
    episodeNumber: number;
    episodeName: string;
  }

  interface Music {
    albumTitle: string;
    albumType?: string | null;
    discNumber?: number | null;
    releaseYear?: number | null;
    trackTitle: string;
    trackNumber: number;
    composer?: string | null;
  }

  interface Detail {
    mediaGuid: string;
    title: string;
    description?: string | null;
    thumbnailStoragePath?: string | null;
    durationSeconds?: number | null;
    releaseDate?: string | null;
    viewCount?: number | null;
    likeCount?: number | null;
    dislikeCount?: number | null;
    averageRating?: number | null;
    commentCount?: number | null;
    ageLimit?: number | null;
    wasLive: boolean;
    hasLiveChat?: boolean;
    availability?: string | null;
    location?: string | null;
    webpageUrl?: string | null;
    externalMediaId?: string | null;
    metadataScrapedAt: string;
    account: {
      accountId: number;
      accountName: string;
      accountHandle: string;
      followerCount?: number | null;
      isVerified: boolean;
    };
    tags: string[];
    categories: string[];
    genres: string[];
    cast: string[];
    artists: string[];
    albumArtists: string[];
    series?: Series | null;
    music?: Music | null;
    userNote?: string | null;
  }

  interface TechnicalStream {
    streamType: string;
    isPrimary: boolean;
    codecName: string;
    codecLongName: string;
    bitRate: number;
    bitDepth?: number | null;
    durationTicks: number;
    language?: string | null;
    video?: {
      width: number;
      height: number;
      avgFrameRate: number;
      hdrType: string;
      colorSpace: string;
      profile: string;
    } | null;
    audio?: {
      channels: number;
      channelLayout: string;
      sampleRateHz: number;
      profile: string;
    } | null;
  }

  interface Technical {
    mediaGuid: string;
    durationTicks: number;
    format?: {
      durationTicks: number;
      startTimeTicks: number;
      formatLongNames: string;
      streamCount: number;
      bitRate: number;
    } | null;
    streams: TechnicalStream[];
    chapters: { title: string; startTicks: number; endTicks: number }[];
  }

  interface Comment {
    commentId: string;
    parentCommentId?: string | null;
    text: string;
    commentTimestamp: string;
    likeCount?: number | null;
    dislikeCount?: number | null;
    isFavorited: boolean;
    isPinned: boolean;
    isUploader: boolean;
    account: {
      accountId: number;
      accountName: string;
      accountHandle: string;
      avatarStoragePath?: string | null;
    };
  }

  interface CommentNode extends Comment {
    replies: CommentNode[];
  }

  interface UpNextCard {
    mediaGuid: string;
    title: string;
    thumbnailStoragePath?: string | null;
    durationSeconds?: number | null;
    releaseDate?: string | null;
    viewCount?: number | null;
    account: { accountId: number; accountName: string; accountHandle: string; platform: string };
  }

  interface MediaVersionOption {
    value: string;
    name: string;
  }

  let detail = $state<Detail | null>(null);
  let captionTracksAvailable = $state<CaptionTrack[]>([]);
  let loadError = $state<string | null>(null);
  let comments = $state<Comment[]>([]);
  let commentThreads = $derived.by(() => buildCommentThreads(comments));
  let commentTotal = $state(0);
  let commentsHaveMore = $state(false);
  let commentPage = $state(1);
  let upNext = $state<UpNextCard[]>([]);
  const visibleUpNext = $derived(upNext.filter(personalFilter()));
  let descriptionExpanded = $state(false);
  let metaTab = $state<'details' | 'technical'>('details');
  let technical = $state<Technical | null>(null);
  let technicalError = $state<string | null>(null);
  const preferences = $derived(browser ? readPlaybackPreferences(page.data.user.subject) : playbackDefaults);
  let viewingActivity: ViewingActivity | undefined;

  function interruptViewingActivity() {
    viewingActivity?.interrupt();
  }

  beforeNavigate(interruptViewingActivity);

  function observeViewingActivity(position: number, rate: number) {
    if (!privateViewing) viewingActivity?.observe(position, rate);
  }

  let privateViewing = $state(browser && sessionStorage.getItem('froststream:private-viewing') === 'true');
  let transcriptOpen = $state(false);
  let chaptersOpen = $state(false);
  let shareStatus = $state('');
  let audioOnly = $state(false);
  let originalIsAudio = $state(false);
  let useAudioRendition = $state(false);
  let audioSource = $state<string | null>(null);
  let audioError = $state('');
  let audioPreparing = $state(false);
  let handoff = $state<{ position: number; playing: boolean } | null>(null);
  let upcoming = $state<{ url: string; title: string; poster: string | null } | null>(null);
  let resolvingNext = $state(false);
  let nextDeadline = $state(0);
  let secondsUntilNext = $state(5);
  let nextRequest = 0;
  const skippedNext = new Set<string>();
  let lastSkippedEnd = -1;
  let chosenSponsorChapter: TimelineSegment | null = null;
  const segments = $derived.by((): TimelineSegment[] => {
    // Technical metadata is shared across copies. Use it only for the newest archived version.
    if (selectedStorage && selectedStorage !== latestVersion?.storageKey ||
        selectedVersion && selectedVersion !== String(latestVersion?.versionNum)) return [];
    return (technical?.chapters ?? []).flatMap((chapter) => {
      const start = ticksToSeconds(chapter.startTicks);
      const end = ticksToSeconds(chapter.endTicks);
      const sponsor = /^\[SponsorBlock\]/i.test(chapter.title);
      const skippable = sponsor && !/\bHighlight\b/i.test(chapter.title);
      return start >= 0 && end >= start ? [{ title: chapter.title, start, end, sponsor, skippable }] : [];
    });
  });
  let watchState = $state<WatchState | null>(null);
  let watchStateLoaded = $state(false);
  let watchedBusy = $state(false);
  let likeState = $state<MediaLikeState | null>(null);
  let likeStateLoaded = $state(false);
  let likeBusy = $state(false);
  // After a manual "mark unwatched", don't let the 95% rule silently re-complete
  // the video during this visit; a natural end still marks it watched.
  let suppressAutoComplete = false;
  let lastProgressSentAt = 0;
  let lastSentPosition = -1;
  // Live local playback position for the server cast menu's "start from current position".
  let livePosition = $state(0);
  // Sidebar tab; chat is the default for live archives that have an ingested replay.
  let sidebarTab = $state<'chat' | 'upNext'>('upNext');
  const chatAvailable = $derived(detail?.hasLiveChat === true);
  let focusMode = $state(false);
  let focusContainer = $state<HTMLElement | undefined>();
  let fullscreenTransitioning = false;
  // The chat/up-next sidebar sits beside the video column; its bottom shouldn't drop past the
  // action-button row (Mark watched / Cast / Save / Version), so its height is measured from
  // that row rather than guessed with a fixed viewport-relative height.
  let videoColumnEl = $state<HTMLElement | undefined>();
  let controlsRowEl = $state<HTMLDivElement | undefined>();
  let sidebarHeightPx = $state<number | null>(null);

  $effect(() => {
    if (!videoColumnEl || !controlsRowEl) {
      return;
    }
    const measure = () => {
      if (!videoColumnEl || !controlsRowEl) {
        return;
      }
      const height = controlsRowEl.getBoundingClientRect().bottom - videoColumnEl.getBoundingClientRect().top;
      sidebarHeightPx = height > 0 ? height : null;
    };
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(videoColumnEl);
    observer.observe(controlsRowEl);
    return () => observer.disconnect();
  });
  // Chat leads for live archives, matching how viewers watch them; the choice is per-video, so
  // it resets when the detail for a new media item arrives.
  $effect(() => {
    sidebarTab = chatAvailable ? 'chat' : 'upNext';
    if (!chatAvailable) focusMode = false;
  });

  async function enterFocusMode() {
    if (!chatAvailable || focusMode || fullscreenTransitioning) return;
    fullscreenTransitioning = true;
    try {
      await resetFullscreenState();
      focusMode = true;
      sidebarTab = 'chat';
      await tick();
      try {
        await focusContainer?.requestFullscreen();
      } catch {
        // The layout still works as a viewport overlay when fullscreen is unavailable or denied.
      }
    } finally {
      fullscreenTransitioning = false;
    }
  }

  async function toggleFocusMode() {
    if (focusMode) {
      if (fullscreenTransitioning) return;
      fullscreenTransitioning = true;
      try {
        await resetFullscreenState();
      } finally {
        fullscreenTransitioning = false;
      }
      return;
    }
    await enterFocusMode();
  }

  async function exitFocusModeForPlayerFullscreen() {
    if (!focusMode || fullscreenTransitioning) return;
    fullscreenTransitioning = true;
    try {
      await resetFullscreenState();
    } finally {
      fullscreenTransitioning = false;
    }
  }

  /**
   * Fully releases whichever element currently owns browser fullscreen. Waiting for the actual
   * event (rather than only the API promise) avoids handing off while Video.js is still restoring
   * its skin, which can otherwise leave the next owner black or incorrectly styled.
   */
  async function resetFullscreenState() {
    if (document.fullscreenElement) {
      await new Promise<void>((resolve) => {
        const onFullscreenChange = () => {
          if (document.fullscreenElement) return;
          document.removeEventListener('fullscreenchange', onFullscreenChange);
          resolve();
        };
        document.addEventListener('fullscreenchange', onFullscreenChange);
        void document.exitFullscreen().catch(() => {
          document.removeEventListener('fullscreenchange', onFullscreenChange);
          resolve();
        });
      });
    }
    focusMode = false;
    await tick();
  }

  $effect(() => {
    const onFullscreenChange = () => {
      if (focusMode && document.fullscreenElement !== focusContainer) focusMode = false;
    };
    document.addEventListener('fullscreenchange', onFullscreenChange);
    return () => document.removeEventListener('fullscreenchange', onFullscreenChange);
  });
  let moreMenuOpen = $state(false);
  let noteMenuOpen = $state(false);
  let moreMenuContainer = $state<HTMLDivElement | null>(null);
  let versionMenuOpen = $state(false);
  let versionMenuContainer = $state<HTMLDivElement | null>(null);
  let selectedVersion = $state('');
  let versions = $state<MetadataVersion[]>([]);
  let versionsLoading = $state(false);
  // Each stored version lives in exactly one storage backend, so the storage keys are
  // derived from the version list; picking one plays that storage's copy.
  let storageMenuOpen = $state(false);
  let storageMenuContainer = $state<HTMLDivElement | null>(null);
  let selectedStorage = $state('');
  let streamChecking = $state(false);
  let streamError = $state<string | null>(null);
  let streamCheckSeq = 0;
  let hlsPreparing = $state(false);
  let hlsPlaybackUrl = $state<string | null>(null);
  let hlsPrepareSeq = 0;
  let player = $state<{
    seekTo: (seconds: number, play?: boolean) => void;
    currentPosition: () => number;
    isPlaying: () => boolean;
  } | null>(null);
  const commentsPageSize = 100;

  // Playback modes persist across videos and sessions. Repeat wins over autoplay:
  // a looping video never fires "ended", so autoplay simply never triggers.
  const playbackModesKey = 'froststream:playback-modes';
  let autoplayEnabled = $state(false);
  let repeatEnabled = $state(false);
  let shuffleEnabled = $state(false);
  // Ordered guids of the active playlist (null = entry not downloaded yet), reported by PlaylistPanel.
  let playlistGuids = $state<(string | null)[]>([]);

  if (browser) {
    try {
      const saved = JSON.parse(localStorage.getItem(playbackModesKey) ?? '{}') as Record<string, unknown>;
      autoplayEnabled = saved.autoplay === true;
      repeatEnabled = saved.repeat === true;
      shuffleEnabled = saved.shuffle === true;
    } catch {
      // Corrupt prefs fall back to everything off.
    }
  }

  $effect(() => {
    const prefs = JSON.stringify({
      autoplay: autoplayEnabled,
      repeat: repeatEnabled,
      shuffle: shuffleEnabled
    });
    if (browser) {
      localStorage.setItem(playbackModesKey, prefs);
    }
  });

  function toggleRepeat() {
    repeatEnabled = !repeatEnabled;
    if (repeatEnabled) cancelNext();
  }

  function toggleShuffle() {
    shuffleEnabled = !shuffleEnabled;
  }

  $effect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.defaultPrevented || event.ctrlKey || event.metaKey || event.altKey) {
        return;
      }

      const target = event.target;

      if (target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement || target instanceof HTMLElement && target.isContentEditable) {
        return;
      }

      const key = event.key.toLowerCase();
      if (key === 'r') {
        event.preventDefault();
        toggleRepeat();
      } else if (key === 's') {
        event.preventDefault();
        toggleShuffle();
      } else if (key === 't' && chatAvailable) {
        event.preventDefault();
        void toggleFocusMode();
      }
    };

    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  });

  $effect(() => {
    if (!moreMenuOpen) {
      noteMenuOpen = false;
      return;
    }
    const onPointerDown = (event: PointerEvent) => {
      if (moreMenuContainer && event.target instanceof Node && !moreMenuContainer.contains(event.target)) {
        moreMenuOpen = false;
      }
    };
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        moreMenuOpen = false;
      }
    };
    document.addEventListener('pointerdown', onPointerDown);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('pointerdown', onPointerDown);
      document.removeEventListener('keydown', onKeyDown);
    };
  });

  $effect(() => {
    if (!versionMenuOpen) {
      return;
    }
    const onPointerDown = (event: PointerEvent) => {
      if (versionMenuContainer && event.target instanceof Node && !versionMenuContainer.contains(event.target)) {
        versionMenuOpen = false;
      }
    };
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        versionMenuOpen = false;
      }
    };
    document.addEventListener('pointerdown', onPointerDown);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('pointerdown', onPointerDown);
      document.removeEventListener('keydown', onKeyDown);
    };
  });

  $effect(() => {
    if (!storageMenuOpen) {
      return;
    }
    const onPointerDown = (event: PointerEvent) => {
      if (storageMenuContainer && event.target instanceof Node && !storageMenuContainer.contains(event.target)) {
        storageMenuOpen = false;
      }
    };
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        storageMenuOpen = false;
      }
    };
    document.addEventListener('pointerdown', onPointerDown);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('pointerdown', onPointerDown);
      document.removeEventListener('keydown', onKeyDown);
    };
  });

  const mediaGuid = $derived(page.params.mediaGuid ?? '');
  // Playlist context: ?ulist= plays through a user playlist, ?list= through a
  // platform (downloaded provider) playlist. Only one panel is shown; ulist wins.
  const userListId = $derived(page.url.searchParams.get('ulist'));
  const platformListId = $derived(page.url.searchParams.get('list'));
  const streamUrl = $derived.by(() => {
    const params = new URLSearchParams();
    if (selectedStorage) {
      params.set('storageKey', selectedStorage);
    }
    if (selectedVersion) {
      params.set('version', selectedVersion);
    }
    const query = params.toString();
    return `/api/media/watch/${mediaGuid}${query ? `?${query}` : ''}`;
  });
  const hlsManifestUrl = $derived.by(() => {
    const params = new URLSearchParams();
    if (selectedStorage) params.set('storageKey', selectedStorage);
    if (selectedVersion) params.set('sourceVersion', selectedVersion);
    const query = params.toString();
    return `/api/media/stream/${mediaGuid}/index.m3u8${query ? `?${query}` : ''}`;
  });
  const latestVersion = $derived(versions.reduce<MetadataVersion | null>(
    (latest, version) => !latest || version.versionNum > latest.versionNum ? version : latest,
    null
  ));
  // Distinct storage keys across all versions, newest version first.
  const storageOptions = $derived.by((): MediaVersionOption[] => {
    const seen = new Set<string>();
    const keys: string[] = [];
    for (const version of [...versions].sort((a, b) => b.versionNum - a.versionNum)) {
      if (version.storageKey && !seen.has(version.storageKey)) {
        seen.add(version.storageKey);
        keys.push(version.storageKey);
      }
    }
    return keys.map((key) => ({ value: key, name: key }));
  });
  // Versions available in the selected storage (or all when none is pinned), plus "Latest".
  const mediaVersionOptions = $derived.by((): MediaVersionOption[] => [
    { value: '', name: 'Latest' },
    ...[...versions]
      .filter((version) => !selectedStorage || version.storageKey === selectedStorage)
      .sort((a, b) => b.versionNum - a.versionNum)
      .map((version) => ({ value: String(version.versionNum), name: `Version ${version.versionNum}` }))
  ]);
  const selectedVersionLabel = $derived(
    mediaVersionOptions.find((option) => option.value === selectedVersion)?.name ?? 'Latest'
  );
  const selectedStorageLabel = $derived(selectedStorage || 'Default');
  const watched = $derived(watchState?.completed === true);
  const liked = $derived(likeState?.liked === true);
  // ?t= wins over the saved position; positions within the first 5s or last 5% are
  // treated as "start over" so a finished video doesn't resume at the outro.
  const startAtParam = $derived.by(() => {
    const raw = page.url.searchParams.get('t');
    const value = raw?.trim() ? Number(raw) : NaN;
    return Number.isFinite(value) && value >= 0 ? value : null;
  });
  const resumeTime = $derived.by(() => {
    if (startAtParam !== null) {
      return startAtParam;
    }
    const state = privateViewing ? null : watchState;
    if (!state || state.completed || !state.positionSeconds || state.positionSeconds < 5) {
      return null;
    }
    if (state.durationSeconds && state.positionSeconds >= state.durationSeconds * 0.95) {
      return null;
    }
    return state.positionSeconds;
  });
  const audioUrl = $derived(`${streamUrl}${streamUrl.includes('?') ? '&' : '?'}audio=true`);
  const posterUrl = $derived(detail?.thumbnailStoragePath ? `/api/media/watch/${mediaGuid}/thumbnail` : null);
  const captionTracks = $derived.by((): TextTrackSource[] => {
    const current = detail;
    if (!current) {
      return [];
    }
    return captionTracksAvailable.map((caption) => ({
      src: caption.url,
      srclang: caption.languageCode,
      label: captionSummary(caption),
      kind: caption.captionType === 'automatic_captions' ? 'captions' : 'subtitles',
      renderer: caption.renderer,
      sourceUrl: caption.sourceUrl
    }));
  });

  $effect(() => {
    if (mediaGuid) {
      untrack(() => void loadAll(mediaGuid));
    }
  });

  $effect(() => {
    const guid = mediaGuid;
    const url = streamUrl;
    if (!guid || loadError) {
      return;
    }
    ++hlsPrepareSeq;
    hlsPreparing = false;
    hlsPlaybackUrl = null;
    originalIsAudio = false;
    useAudioRendition = false;
    void checkStreamAvailability(guid, url);
  });

  $effect(() => {
    if (!audioOnly || streamChecking) return;
    const useOriginal = originalIsAudio && !useAudioRendition;
    const url = useOriginal ? streamUrl : audioUrl;
    const request = new AbortController();
    audioSource = null;
    audioError = '';
    if (useOriginal) audioSource = url;
    else void prepareAudio(url, request.signal);
    return () => request.abort();
  });

  $effect(() => {
    if (!upcoming || !autoplayEnabled || repeatEnabled || preferences.confirmNext) return;
    const deadline = nextDeadline;
    const timer = setInterval(() => {
      secondsUntilNext = Math.max(0, Math.ceil((deadline - Date.now()) / 1000));
      if (secondsUntilNext === 0) void playNext();
    }, 200);
    return () => clearInterval(timer);
  });

  function togglePrivateViewing() {
    interruptViewingActivity();
    privateViewing = !privateViewing;
    sessionStorage.setItem('froststream:private-viewing', String(privateViewing));
    if (!privateViewing) void loadWatchState(mediaGuid);
  }

  async function copyTimestamp() {
    const url = new URL(page.url.href);
    url.searchParams.set('t', String(Math.floor(player?.currentPosition() ?? livePosition)));
    url.hash = '';
    try {
      await navigator.clipboard.writeText(url.href);
      shareStatus = 'Timestamp link copied.';
    } catch {
      shareStatus = 'Could not copy the timestamp link.';
    }
  }

  function toggleAudioOnly() {
    if (player) handoff = { position: player.currentPosition(), playing: player.isPlaying() };
    audioOnly = !audioOnly;
    audioPreparing = false;
    useAudioRendition = false;
    audioSource = null;
    audioError = '';
    lastSkippedEnd = -1;
  }

  async function prepareAudio(url: string, signal: AbortSignal) {
    audioPreparing = true;
    try {
      while (!signal.aborted) {
        // A one-byte range lets us inspect the status body while encoding and avoid downloading the rendition twice.
        const response = await fetch(url, { signal, cache: 'no-store', headers: { Range: 'bytes=0-0' } });
        if (signal.aborted) return;
        if (response.status === 200 || response.status === 206) {
          void response.body?.cancel();
          audioSource = url;
          return;
        }
        if (response.status !== 202) throw new Error(`Audio playback is unavailable (status ${response.status}).`);
        const rendition = await response.json() as { status?: string };
        if (rendition.status === 'failed') throw new Error('The audio rendition could not be encoded.');
        await new Promise((resolve) => setTimeout(resolve, 2000));
      }
    } catch (error) {
      if (!signal.aborted) audioError = error instanceof Error ? error.message : 'Could not prepare audio.';
    } finally {
      if (!signal.aborted) audioPreparing = false;
    }
  }

  async function loadAll(guid: string) {
    interruptViewingActivity();
    viewingActivity = new ViewingActivity(guid);
    detail = null;
    captionTracksAvailable = [];
    loadError = null;
    comments = [];
    commentTotal = 0;
    commentsHaveMore = false;
    commentPage = 1;
    descriptionExpanded = false;
    metaTab = 'details';
    technical = null;
    technicalError = null;
    cancelNext();
    skippedNext.clear();
    upNext = [];
    handoff = null;
    lastSkippedEnd = -1;
    shareStatus = '';
    transcriptOpen = false;
    chaptersOpen = false;
    chosenSponsorChapter = null;
    watchState = null;
    watchStateLoaded = false;
    likeState = null;
    likeStateLoaded = false;
    likeBusy = false;
    suppressAutoComplete = false;
    lastProgressSentAt = 0;
    lastSentPosition = -1;
    livePosition = 0;
    selectedVersion = '';
    versions = [];
    selectedStorage = '';
    versionsLoading = false;
    streamChecking = false;
    streamError = null;
    ++hlsPrepareSeq;
    hlsPreparing = false;
    hlsPlaybackUrl = null;
    player = null;

    await Promise.all([
      loadDetail(guid),
      loadCaptionTracks(guid),
      loadComments(guid),
      loadUpNext(guid),
      loadWatchState(guid),
      loadTechnical(guid),
      loadLikeState(guid),
      loadVersions(guid)
    ]);
  }

  async function checkStreamAvailability(guid: string, url: string) {
    const seq = ++streamCheckSeq;
    streamChecking = true;
    streamError = null;
    try {
      const response = await fetch(url, { method: 'HEAD', cache: 'no-store' });
      if (seq !== streamCheckSeq || guid !== mediaGuid || url !== streamUrl) {
        return;
      }
      if (response.ok) {
        originalIsAudio = response.headers.get('content-type')?.startsWith('audio/') === true;
        return;
      }
      if (response.status === 404) {
        streamError =
          'The archived media file is missing from storage. If this item was downloaded before the storage mount was fixed, queue it again with Force download enabled.';
        return;
      }
      if (requiresLogin(response.status)) {
        streamError = 'Your session has expired. Log in again before playback.';
        return;
      }
      if (response.status === 403) {
        streamError = 'You do not have permission to play this media.';
        return;
      }
      streamError = `The media stream is not available right now (status ${response.status}).`;
    } catch (err) {
      if (seq === streamCheckSeq && guid === mediaGuid && url === streamUrl) {
        streamError = err instanceof Error ? err.message : 'Could not check media stream availability.';
      }
    } finally {
      if (seq === streamCheckSeq && guid === mediaGuid && url === streamUrl) {
        streamChecking = false;
      }
    }
  }

  async function prepareCompatibleStream() {
    if (hlsPlaybackUrl) {
      streamError = 'The compatible stream could not be played in this browser.';
      return;
    }
    if (hlsPreparing) return;
    const url = hlsManifestUrl;
    const seq = ++hlsPrepareSeq;
    hlsPreparing = true;
    streamError = null;
    try {
      while (seq === hlsPrepareSeq && url === hlsManifestUrl) {
        const response = await fetch(url, { cache: 'no-store' });
        if (seq !== hlsPrepareSeq || url !== hlsManifestUrl) return;
        if (response.status === 200) {
          hlsPlaybackUrl = url;
          return;
        }
        if (response.status !== 202) {
          throw new Error(`Compatible stream could not be prepared (status ${response.status}).`);
        }
        const result = await response.json() as { status?: string };
        if (result.status === 'failed') {
          throw new Error('The compatible stream could not be encoded. Check the rendition queue for details.');
        }
        await new Promise((resolve) => setTimeout(resolve, 2000));
      }
    } catch (error) {
      if (seq === hlsPrepareSeq) {
        streamError = error instanceof Error ? error.message : 'Compatible stream is unavailable.';
      }
    } finally {
      if (seq === hlsPrepareSeq) hlsPreparing = false;
    }
  }

  async function loadVersions(guid: string) {
    versionsLoading = true;
    try {
      const response = await getMetadataVersions(guid);
      versions = response.versions ?? [];
      // Default to the storage that holds the latest version, matching the previous
      // "resolve latest" playback behaviour.
      selectedStorage = latestVersion?.storageKey ?? '';
    } catch {
      versions = [];
      selectedStorage = '';
    } finally {
      versionsLoading = false;
    }
  }

  function selectStorage(key: string) {
    if (key !== selectedStorage) {
      selectedStorage = key;
      // Versions are storage-specific; fall back to the newest one in the chosen storage.
      selectedVersion = '';
    }
    storageMenuOpen = false;
  }

  async function loadWatchState(guid: string) {
    if (privateViewing) {
      watchStateLoaded = true;
      return;
    }
    try {
      const result = await getWatchState(guid);
      if (guid === mediaGuid && !privateViewing) watchState = result;
    } catch {
      if (guid === mediaGuid && !privateViewing) watchState = null;
    } finally {
      if (guid === mediaGuid) watchStateLoaded = true;
    }
  }

  async function loadLikeState(guid: string) {
    try {
      likeState = await getLikeState(guid);
    } catch {
      likeState = null;
    } finally {
      likeStateLoaded = true;
    }
  }

  function handlePlaybackProgress(positionSeconds: number, durationSeconds: number | null) {
    livePosition = positionSeconds;
    if (chosenSponsorChapter && (positionSeconds < chosenSponsorChapter.start - 0.05 || positionSeconds >= chosenSponsorChapter.end)) {
      chosenSponsorChapter = null;
    }
    if (preferences.skipSponsors && player?.isPlaying()) {
      if (positionSeconds < lastSkippedEnd - 0.5 || positionSeconds >= lastSkippedEnd + 0.5) lastSkippedEnd = -1;
      const segment = segments.find((item) => item.skippable && item !== chosenSponsorChapter && item.end !== lastSkippedEnd &&
        positionSeconds >= item.start && positionSeconds < item.end && item.end - item.start >= 0.15);
      if (segment) {
        lastSkippedEnd = segment.end;
        if (!privateViewing) viewingActivity?.skip(segment.end - positionSeconds);
        player.seekTo(segment.end, false);
        return;
      }
    }
    if (privateViewing) return;
    const now = Date.now();
    if (now - lastProgressSentAt < 10_000 || Math.abs(positionSeconds - lastSentPosition) < 2) {
      return;
    }
    lastProgressSentAt = now;
    lastSentPosition = positionSeconds;

    const nearEnd = durationSeconds !== null && positionSeconds >= durationSeconds * 0.95;
    const completed = watched || nearEnd && !suppressAutoComplete;
    const guid = mediaGuid;
    updateWatchState(guid, { positionSeconds, durationSeconds, completed })
      .then((state) => {
        if (guid === mediaGuid && !privateViewing) {
          watchState = state;
        }
      })
      .catch(() => {
        // Progress reporting is best-effort; the next tick retries.
      });
  }

  function handlePlaybackEnded() {
    suppressAutoComplete = false;
    const guid = mediaGuid;
    const duration = watchState?.durationSeconds ?? detail?.durationSeconds ?? null;
    if (!privateViewing) {
      viewingActivity?.complete();
      updateWatchState(guid, { positionSeconds: duration, durationSeconds: duration, completed: true })
        .then((state) => {
          if (guid === mediaGuid && !privateViewing) watchState = state;
        })
        .catch(() => {});
    }
    void queueNext(guid);
  }

  function handlePlaybackStarted() {
    skippedNext.clear();
    cancelNext();
  }

  function cancelNext() {
    ++nextRequest;
    upcoming = null;
    resolvingNext = false;
  }

  async function queueNext(current: string) {
    if (repeatEnabled || !autoplayEnabled) return;
    const request = ++nextRequest;
    upcoming = null;
    resolvingNext = true;
    try {
      const target = await pickNextTarget(current);
      if (!target || request !== nextRequest || current !== mediaGuid) return;
      const guid = target.split('?')[0].split('/').at(-1)!;
      let card: { title: string; thumbnailStoragePath?: string | null } | undefined =
        visibleUpNext.find((item) => item.mediaGuid === guid);
      if (!card) {
        try {
          const response = await fetch(`/api/metadata/${guid}`);
          if (response.ok) card = await response.json() as Detail;
        } catch {
          // The navigation target is still available without its preview.
        }
      }
      if (request !== nextRequest || current !== mediaGuid || !autoplayEnabled || repeatEnabled) return;
      upcoming = {
        url: target,
        title: card?.title ?? 'Next video',
        poster: card?.thumbnailStoragePath ? `/api/media/watch/${guid}/thumbnail` : null
      };
      secondsUntilNext = 5;
      nextDeadline = Date.now() + 5000;
    } finally {
      if (request === nextRequest) resolvingNext = false;
    }
  }

  async function playNext() {
    const target = upcoming?.url;
    if (!target) return;
    cancelNext();
    await goto(target);
  }

  function skipNext() {
    const target = upcoming?.url.split('?')[0].split('/').at(-1);
    if (target) skippedNext.add(target);
    void queueNext(mediaGuid);
  }

  async function pickNextTarget(current: string): Promise<string | null> {
    if (userListId || platformListId) {
      const listQuery = userListId
        ? `?ulist=${encodeURIComponent(userListId)}`
        : `?list=${encodeURIComponent(platformListId ?? '')}`;
      if (shuffleEnabled) {
        const pool = playlistGuids.filter((guid): guid is string => guid !== null && guid !== current && !skippedNext.has(guid));
        if (pool.length === 0) {
          return null;
        }
        return `/watch/${pool[Math.floor(Math.random() * pool.length)]}${listQuery}`;
      }
      const index = playlistGuids.indexOf(current);
      const next = playlistGuids.slice(index + 1).find((guid) => guid !== null && guid !== current && !skippedNext.has(guid));
      return next ? `/watch/${next}${listQuery}` : null;
    }

    if (shuffleEnabled) {
      try {
        const response = await fetch(`/api/metadata/random?exclude=${encodeURIComponent(current)}`);
        if (!response.ok) {
          return null;
        }
        const data = await response.json() as { mediaGuid?: string };
        return data.mediaGuid && data.mediaGuid !== current && !skippedNext.has(data.mediaGuid) ? `/watch/${data.mediaGuid}` : null;
      } catch {
        return null;
      }
    }
    const next = visibleUpNext.find((item) => !skippedNext.has(item.mediaGuid));
    return next ? `/watch/${next.mediaGuid}` : null;
  }

  async function toggleWatched() {
    if (privateViewing || watchedBusy || !watchStateLoaded) {
      return;
    }
    watchedBusy = true;
    const guid = mediaGuid;
    try {
      const state = watched ? await markUnwatched(guid) : await markWatched(guid);
      suppressAutoComplete = !state.completed;
      if (guid === mediaGuid) {
        watchState = state;
      }
    } catch {
      // Leave the current toggle state; the user can retry.
    } finally {
      watchedBusy = false;
    }
  }

  async function toggleLike() {
    if (likeBusy || !likeStateLoaded) {
      return;
    }
    likeBusy = true;
    const guid = mediaGuid;
    try {
      const state = liked ? await unlikeMedia(guid) : await likeMedia(guid);
      if (guid === mediaGuid) {
        likeState = state;
      }
    } catch {
      // Leave the current toggle state; the user can retry.
    } finally {
      likeBusy = false;
    }
  }

  async function loadDetail(guid: string) {
    try {
      const response = await fetch(`/api/metadata/${guid}`);
      if (!response.ok) {
        loadError =
          requiresLogin(response.status)
            ? 'Your session has expired — log in again from the button in the top bar.'
            : response.status === 404
              ? 'This video does not exist on the server.'
              : `Could not load the video (status ${response.status}).`;
        return;
      }
      detail = await response.json() as Detail;
    } catch(err) {
      loadError = err instanceof Error ? err.message : 'Could not load the video.';
    }
  }

  async function loadCaptionTracks(guid: string) {
    try {
      const tracks = await listCaptionTracks(guid);
      if (guid === mediaGuid) {
        captionTracksAvailable = tracks;
      }
    } catch {
      // Captions are optional; playback and metadata can still load without them.
    }
  }

  async function loadComments(guid: string) {
    try {
      const allComments: Comment[] = [];
      let page = 1;
      let totalCount = 0;

      while (true) {
        const response = await fetch(`/api/metadata/${guid}/comments?page=${page}&pageSize=${commentsPageSize}`);
        if (!response.ok) {
          return;
        }

        const data = await response.json() as { 
          items: Comment[];
          page: number;
          totalCount: number;
          hasMore: boolean;
        };

        allComments.push(...data.items);
        totalCount = data.totalCount;
        commentPage = data.page;

        if (!data.hasMore) {
          break;
        }

        page += 1;
      }

      comments = allComments;
      commentTotal = totalCount;
      commentsHaveMore = false;
    } catch {
      // Comments are secondary; the player is the page's real content.
    }
  }

  function buildCommentThreads(items: Comment[]): CommentNode[] {
    const nodes = new Map<string, CommentNode>();
    const roots: CommentNode[] = [];

    for (const comment of items) {
      nodes.set(comment.commentId, { ...comment, replies: [] });
    }

    for (const node of nodes.values()) {
      const parentId = node.parentCommentId?.trim();
      const parent = parentId ? nodes.get(parentId) : null;
      if (parent) {
        parent.replies.push(node);
      } else {
        roots.push(node);
      }
    }

    const compare = (left: CommentNode, right: CommentNode) => (right.isPinned ? 1 : 0) - (left.isPinned ? 1 : 0) || new Date(right.commentTimestamp).getTime() - new Date(left.commentTimestamp).getTime() || left.commentId.localeCompare(right.commentId);
    const compareReplies = (left: CommentNode, right: CommentNode) => new Date(left.commentTimestamp).getTime() - new Date(right.commentTimestamp).getTime() || left.commentId.localeCompare(right.commentId);

    const sortTree = (nodesToSort: CommentNode[], isReplyLevel: boolean) => {
      nodesToSort.sort(isReplyLevel ? compareReplies : compare);
      for (const node of nodesToSort) {
        if (node.replies.length > 0) {
          sortTree(node.replies, true);
        }
      }
    };

    sortTree(roots, false);
    return roots;
  }

  async function loadUpNext(guid: string) {
    try {
      const response = await fetch('/api/metadata?page=1&pageSize=12&sortBy=release_date&sortOrder=desc');
      if (!response.ok) {
        return;
      }
      const data = await response.json() as { items: UpNextCard[] };
      if (guid !== mediaGuid) return;
      upNext = data.items.filter((item) => item.mediaGuid !== guid).slice(0, 10);
    } catch {
      // The rail is optional.
    }
  }

  function openTechnicalTab() {
    metaTab = 'technical';
  }

  async function loadTechnical(guid: string) {
    try {
      const response = await fetch(`/api/metadata/${guid}/technical`);
      if (guid !== mediaGuid) return;
      if (!response.ok) {
        technicalError =
          response.status === 404
            ? 'No technical metadata was archived for this video.'
            : `Could not load technical metadata (status ${response.status}).`;
        return;
      }
      const result = await response.json() as Technical;
      if (guid === mediaGuid) technical = result;
    } catch(err) {
      if (guid === mediaGuid) technicalError = err instanceof Error ? err.message : 'Could not load technical metadata.';
    }
  }

  function formatFullDate(iso: string | null | undefined): string | null {
    if (!iso) {
      return null;
    }
    const date = new Date(iso);
    if (Number.isNaN(date.getTime())) {
      return null;
    }
    return date.toLocaleDateString(undefined, { year: 'numeric', month: 'long', day: 'numeric' });
  }

  function formatTicks(ticks: number | null | undefined): string | null {
    return ticks && ticks > 0 ? formatDuration(ticks / 10_000_000) : null;
  }

  function ticksToSeconds(ticks: number | null | undefined): number {
    return ticks && ticks > 0 ? ticks / 10_000_000 : 0;
  }

  function seekToChapter(seconds: number) {
    // An explicit chapter selection takes precedence over automatic skipping for that section.
    chosenSponsorChapter = segments.find((segment) => segment.start === seconds && segment.skippable) ?? null;
    player?.seekTo(seconds);
  }

  function formatBitRate(bps: number | null | undefined): string | null {
    if (!bps || bps <= 0) {
      return null;
    }
    return bps >= 1_000_000 ? `${(bps / 1_000_000).toFixed(1)} Mbps` : `${Math.round(bps / 1000)} kbps`;
  }

  function seriesSummary(series: Series): string {
    const season = series.seasonName
      ? `${series.seasonName} (Season ${series.seasonNumber})`
      : `Season ${series.seasonNumber}`;
    return `${series.seriesName} · ${season} · Episode ${series.episodeNumber}: ${series.episodeName}`;
  }

  function musicSummary(music: Music): string {
    return [
      `${music.trackTitle} (track ${music.trackNumber})`,
      music.albumTitle,
      music.composer ? `composed by ${music.composer}` : null,
      music.releaseYear ? String(music.releaseYear) : null
    ]
      .filter(Boolean)
      .join(' · ');
  }

  function captionSummary(caption: CaptionTrack): string {
    const label = caption.name || caption.languageCode;
    return caption.captionType === 'automatic_captions' ? `${label} (auto)` : label;
  }

  function streamSummary(stream: TechnicalStream): string {
    const parts: (string | null)[] = [];
    if (stream.video) {
      parts.push(`${stream.video.width}×${stream.video.height}`);
      if (stream.video.avgFrameRate > 0) {
        parts.push(`${Math.round(stream.video.avgFrameRate * 100) / 100} fps`);
      }
      if (stream.video.hdrType && stream.video.hdrType.toLowerCase() !== 'none') {
        parts.push(stream.video.hdrType);
      }
      if (stream.video.profile) {
        parts.push(stream.video.profile);
      }
    }
    if (stream.audio) {
      parts.push(stream.audio.channelLayout || `${stream.audio.channels}ch`);
      if (stream.audio.sampleRateHz > 0) {
        parts.push(`${(stream.audio.sampleRateHz / 1000).toFixed(1)} kHz`);
      }
      if (stream.audio.profile) {
        parts.push(stream.audio.profile);
      }
    }
    parts.push(formatBitRate(stream.bitRate));
    if (stream.bitDepth) {
      parts.push(`${stream.bitDepth}-bit`);
    }
    if (stream.language) {
      parts.push(stream.language);
    }
    return parts.filter(Boolean).join(' · ');
  }

  const detailRows = $derived.by(() => {
    if (!detail) {
      return [] as { label: string; value: string; href?: string }[];
    }
    const rows: { label: string; value: string; href?: string }[] = [];
    const push = (label: string, value: string | null | undefined, href?: string) => {
      if (value) {
        rows.push(href ? { label, value, href } : { label, value });
      }
    };
    push('Released', formatFullDate(detail.releaseDate));
    push('Duration', formatDuration(detail.durationSeconds));
    push('Views', detail.viewCount?.toLocaleString());
    push('Likes', detail.likeCount?.toLocaleString());
    push('Dislikes', detail.dislikeCount?.toLocaleString());
    push('Rating', detail.averageRating != null ? detail.averageRating.toFixed(1) : null);
    push('Comments', detail.commentCount?.toLocaleString());
    push('Age limit', detail.ageLimit ? `${detail.ageLimit}+` : null);
    push('Availability', detail.availability);
    push('Live broadcast', detail.wasLive ? 'Yes' : null);
    push('Location', detail.location);
    push('Source', detail.webpageUrl, detail.webpageUrl ?? undefined);
    push('External ID', detail.externalMediaId);
    push(
      'Captions',
      captionTracksAvailable.length > 0 ? captionTracksAvailable.map(captionSummary).join(', ') : null
    );
    push('Metadata archived', formatFullDate(detail.metadataScrapedAt));
    return rows;
  });

  function upNextMeta(card: UpNextCard): string {
    return [formatCount(card.viewCount), formatRelativeDate(card.releaseDate)]
      .filter(Boolean)
      .join(' · ');
  }

  function thumbnailUrl(card: UpNextCard): string | null {
    return card.thumbnailStoragePath ? `/api/media/watch/${card.mediaGuid}/thumbnail` : null;
  }

  function hideBrokenImage(event: Event) {
    if (event.currentTarget instanceof HTMLImageElement) {
      event.currentTarget.hidden = true;
    }
  }
</script>

<svelte:window onpagehide={interruptViewingActivity} />

<svelte:head>
  <title>{detail ? `${detail.title} · FrostStream` : 'Watch · FrostStream'}</title>
</svelte:head>

<div
  class={focusMode
    ? 'fixed inset-0 z-50 grid min-h-0 grid-cols-1 grid-rows-[minmax(0,1fr)] gap-4 overflow-hidden bg-base-100 p-3 lg:grid-cols-[minmax(0,1fr)_minmax(24rem,32rem)] lg:p-5'
    : 'grid gap-8 xl:grid-cols-[minmax(0,1fr)_360px]'}
  bind:this={focusContainer}
>
  {#snippet nextOverlay()}
  {#if (upcoming || resolvingNext) && autoplayEnabled && !repeatEnabled}
    <div class="absolute inset-x-2 top-2 z-20 mx-auto max-w-md rounded-box bg-base-100 p-3 text-base-content shadow-xl" aria-label="Up next">
      {#if upcoming}
        <div class="flex items-center gap-3">
          {#if upcoming.poster}<img src={upcoming.poster} alt="" class="hidden aspect-video w-24 rounded-field object-cover sm:block" />{/if}
          <div class="min-w-0">
            <p class="text-xs text-base-content/70">
              {preferences.confirmNext ? 'Continue watching?' : `Up next in ${secondsUntilNext}s`}
            </p>
            <p class="truncate font-semibold" title={upcoming.title}>{upcoming.title}</p>
          </div>
        </div>
        <div class="mt-2 flex flex-wrap gap-2">
          <button type="button" class="btn btn-sm" onclick={playNext}>Play now</button>
          <button type="button" class="btn btn-sm btn-ghost" onclick={skipNext}>Skip</button>
          <button type="button" class="btn btn-sm btn-ghost" onclick={cancelNext}>Cancel</button>
        </div>
      {:else}
        <div class="flex items-center justify-between gap-2">
          <p role="status" class="text-sm">Finding the next video…</p>
          <button type="button" class="btn btn-sm btn-ghost" onclick={cancelNext}>Cancel</button>
        </div>
      {/if}
    </div>
  {/if}
{/snippet}

<section class={focusMode ? 'min-h-0 min-w-0' : 'min-w-0'} aria-label="Video player" bind:this={videoColumnEl}>
    {#if loadError}
      <div
        class="alert alert-error flex aspect-video items-center justify-center p-6 text-sm"
        role="alert"
      >
        <CircleAlert class="h-5 w-5 shrink-0" />
        <span>{loadError}</span>
      </div>
    {:else}
      <div class={audioOnly ? 'relative min-h-24 rounded-box bg-black p-3' : focusMode ? 'h-full min-h-0 overflow-hidden rounded-box bg-black shadow-2xl shadow-black/30' : 'aspect-video overflow-hidden rounded-box bg-black shadow-2xl shadow-black/30'}>
        {#if audioOnly}
          {#if audioError}
            <p role="alert" class="p-4 text-sm text-white">{audioError}</p>
          {:else if audioPreparing || !audioSource || !watchStateLoaded}
            <p role="status" class="p-4 text-sm text-white">Preparing audio playback…</p>
          {:else}
            {#key audioSource}
              <VideoJs10AudioPlayer
                bind:this={player}
                src={audioSource}
                startTime={handoff?.position ?? resumeTime}
                autoplay={handoff?.playing ?? autoplayEnabled}
                loop={repeatEnabled}
                {preferences}
                {segments}
                onActivity={observeViewingActivity}
                onActivityInterrupted={interruptViewingActivity}
                onProgress={handlePlaybackProgress}
                onPlay={handlePlaybackStarted}
                onEnded={handlePlaybackEnded}
                onError={() => {
                  if (audioSource === streamUrl) useAudioRendition = true;
                  else audioError = 'This audio stream could not be played.';
                }}
              />
            {/key}
          {/if}
          {@render nextOverlay()}
        {:else if !watchStateLoaded || streamChecking || hlsPreparing}
          <div class="grid h-full w-full place-items-center">
            <div class="text-center text-sm text-white/70">
              <span class="loading loading-spinner loading-md"></span>
              {#if hlsPreparing}<p class="mt-3">Preparing a compatible stream…</p>{/if}
            </div>
          </div>
        {:else if streamError}
          <div class="flex h-full items-center justify-center p-6">
            <div class="max-w-xl rounded-box border-[length:var(--border)] border-warning/30 bg-warning/10 p-5 text-center text-warning">
              <CircleAlert class="mx-auto h-8 w-8 text-warning" />
              <h2 class="mt-3 text-base font-bold text-warning">Playback unavailable</h2>
              <p class="mt-2 text-sm leading-6 text-warning">{streamError}</p>
            </div>
          </div>
        {:else}
          {#key `${streamUrl}:${hlsPlaybackUrl ?? 'original'}`}
            <VideoJs10Player
              bind:this={player}
              src={hlsPlaybackUrl ?? streamUrl}
              hls={hlsPlaybackUrl !== null}
              poster={posterUrl}
              tracks={captionTracks}
              startTime={handoff?.position ?? resumeTime}
              {preferences}
              {segments}
              overlay={nextOverlay}
              onPlay={handlePlaybackStarted}
              loop={repeatEnabled}
              autoplay={handoff?.playing ?? autoplayEnabled}
              repeatEnabled={repeatEnabled}
              shuffleEnabled={shuffleEnabled}
              focusAvailable={chatAvailable}
              focusActive={focusMode}
              onToggleRepeat={toggleRepeat}
              onToggleShuffle={toggleShuffle}
              onToggleFocus={toggleFocusMode}
              onFocusToFullscreen={exitFocusModeForPlayerFullscreen}
              onActivity={observeViewingActivity}
              onActivityInterrupted={interruptViewingActivity}
              onProgress={handlePlaybackProgress}
              onEnded={handlePlaybackEnded}
              onPlaybackStalled={prepareCompatibleStream}
            />
          {/key}
        {/if}
      </div>
    {/if}

    {#if !focusMode}
    {#if detail}
      <h1 class="mt-4 text-xl font-bold tracking-tight text-base-content sm:text-2xl">{detail.title}</h1>
      {#if captionTracksAvailable.length}
        <div class="mt-3">
          <button type="button" class="btn btn-sm" aria-expanded={transcriptOpen} onclick={() => transcriptOpen = !transcriptOpen}>Transcript</button>
        </div>
      {/if}
      {#if transcriptOpen && captionTracksAvailable.length}
        <Transcript tracks={captionTracksAvailable} seek={(seconds) => player?.seekTo(seconds)} />
      {/if}

      <div class="mt-3 flex flex-wrap items-center justify-between gap-3">
          <div class="flex items-center gap-3">
            <a
              href={`/channel/${detail.account.accountId}`}
              aria-label={`Open ${channelDisplayName(detail.account)}'s channel`}
              class={`relative grid h-10 w-10 shrink-0 place-items-center overflow-hidden rounded-full bg-gradient-to-br ${accentFor(detail.account.accountName)} text-xs font-bold text-base-content`}
            >
              {initialsFor(detail.account.accountName)} 
              <img
                src={`/api/media/watch/accounts/${detail.account.accountId}/avatar`}
                alt=""
                loading="lazy"
                decoding="async"
                class="absolute inset-0 h-full w-full object-cover"
                onerror={hideBrokenImage}
              />
            </a>
            <div class="min-w-0">
            <p class="flex items-center gap-1 text-sm font-semibold text-base-content/90">
              <a href={`/channel/${detail.account.accountId}`} class="hover:text-base-content">
                {channelDisplayName(detail.account)}
              </a>
                {#if detail.account.isVerified}
                  <span class="text-primary" title="Verified">✓</span>
                {/if}
              </p>
              {#if formatCount(detail.account.followerCount)}
                <p class="text-xs text-base-content/50">{formatCount(detail.account.followerCount)} subscribers</p>
              {:else}
                <p class="text-xs text-base-content/50">@{detail.account.accountHandle}</p>
              {/if}
            </div>
          </div>

        <div class="flex items-center gap-2" bind:this={controlsRowEl}>
            <button
              type="button"
              onclick={toggleLike}
              disabled={!likeStateLoaded || likeBusy}
              aria-pressed={liked}
              aria-label={liked ? 'Remove from favorites' : 'Add to favorites'}
              title={liked ? 'Remove from favorites' : 'Add to favorites'}
              class="btn btn-sm btn-neutral px-2 text-xs disabled:opacity-60"
            >
            <Heart class="h-4 w-4" fill={liked ? 'currentColor' : 'none'} />
            </button>
            <button
              type="button"
              onclick={toggleWatched}
              disabled={privateViewing || !watchStateLoaded || watchedBusy}
              aria-pressed={watched}
              title={watched ? 'Mark as unwatched' : 'Mark as watched'}
              class="btn btn-sm btn-neutral text-xs disabled:opacity-60"
            >
              <CircleCheck class="h-4 w-4" />
              {#if watched}
                Watched
              {:else}
                Mark watched
              {/if}
            </button>
            <CastDropdown
              mediaGuid={mediaGuid}
              title={detail.title}
              posterUrl={posterUrl}
              captionLanguages={captionTracksAvailable}
              position={livePosition}
              storageKey={selectedStorage || null}
              version={selectedVersion ? Number(selectedVersion) : null}
            />
            {#if storageOptions.length > 0}
              <div class="relative" bind:this={storageMenuContainer}>
                <button
                  type="button"
                  onclick={() => storageMenuOpen = !storageMenuOpen}
                  aria-haspopup="menu"
                  aria-expanded={storageMenuOpen}
                  disabled={versionsLoading}
                  class="btn btn-sm btn-neutral text-xs disabled:cursor-wait disabled:opacity-60"
                >
                  {#if versionsLoading}
                    <span class="loading loading-spinner loading-xs"></span>
                    Storage
                  {:else}
                    Storage 
                  <span class="badge badge-ghost badge-sm max-w-24 truncate">{selectedStorageLabel}</span>
                    <ChevronDown class="h-3.5 w-3.5" />
                  {/if}
                </button>

                {#if storageMenuOpen}
                  <div
                    class="absolute right-0 z-30 mt-2 w-64 rounded-box border-[length:var(--border)] border-base-300 bg-base-200/95 p-2 shadow-2xl shadow-black/50 backdrop-blur"
                    role="menu"
                    aria-label="Select storage backend"
                  >
                    <div class="space-y-1">
                      {#each storageOptions as option (option.value)}
                        <button
                          type="button"
                          role="menuitemradio"
                          aria-checked={selectedStorage === option.value}
                          onclick={() => selectStorage(option.value)}
                          class={[
                            'flex w-full items-center justify-between gap-3 rounded-field px-3 py-2 text-left text-sm transition',
                            selectedStorage === option.value
                              ? 'bg-primary/15 text-primary'
                              : 'text-base-content/90 hover:bg-base-300/70'
                          ]}
                        >
                          <span class="truncate">{option.name}</span>
                          {#if selectedStorage === option.value}
                            <CircleCheck class="h-4 w-4 shrink-0 text-primary" />
                          {/if}
                        </button>
                      {/each}
                    </div>
                  </div>
                {/if}
              </div>
            {/if}
            <div class="relative" bind:this={versionMenuContainer}>
              <button
                type="button"
                onclick={() => versionMenuOpen = !versionMenuOpen}
                aria-haspopup="menu"
                aria-expanded={versionMenuOpen}
                disabled={versionsLoading}
                class="btn btn-sm btn-neutral text-xs disabled:cursor-wait disabled:opacity-60"
              >
                {#if versionsLoading}
                  <span class="loading loading-spinner loading-xs"></span>
                  Versions
                {:else}
                  Version 
                <span class="badge badge-ghost badge-sm max-w-24 truncate">{selectedVersionLabel}</span>
                  <ChevronDown class="h-3.5 w-3.5" />
                {/if}
              </button>

              {#if versionMenuOpen}
                <div
                  class="absolute right-0 z-30 mt-2 w-64 rounded-box border-[length:var(--border)] border-base-300 bg-base-200/95 p-2 shadow-2xl shadow-black/50 backdrop-blur"
                  role="menu"
                  aria-label="Select media version"
                >
                  <div class="space-y-1">
                    {#each mediaVersionOptions as option (option.value)}
                      <button
                        type="button"
                        role="menuitemradio"
                        aria-checked={selectedVersion === option.value}
                        onclick={() => {
                          selectedVersion = option.value;
                          versionMenuOpen = false;
                        }}
                        class={[
                          'flex w-full items-center justify-between gap-3 rounded-field px-3 py-2 text-left text-sm transition',
                          selectedVersion === option.value
                            ? 'bg-primary/15 text-primary'
                            : 'text-base-content/90 hover:bg-base-300/70'
                        ]}
                      >
                        <span class="truncate">{option.name}</span>
                        {#if selectedVersion === option.value}
                          <CircleCheck class="h-4 w-4 shrink-0 text-primary" />
                        {/if}
                      </button>
                    {/each}
                  </div>
                </div>
              {/if}
            </div>
            <SaveToPlaylistButton mediaGuid={mediaGuid} />
            <div class="relative" bind:this={moreMenuContainer}>
              <button
                type="button"
                aria-label="More actions"
                aria-haspopup="menu"
                aria-expanded={moreMenuOpen}
                onclick={() => moreMenuOpen = !moreMenuOpen}
                class="btn btn-sm btn-neutral px-2 text-xs"
            >
              <Ellipsis class="h-4 w-4" />
            </button>

              {#if moreMenuOpen}
                <div
                  class="absolute right-0 top-full z-40 mt-2 w-80 rounded-box border-[length:var(--border)] border-base-content/20 bg-base-100 p-1.5 shadow-2xl shadow-black/50"
                  role="menu"
                  aria-label="More actions"
                >
                  <a
                    role="menuitem"
                    href={`/search?similar=${mediaGuid}`}
                    onclick={() => moreMenuOpen = false}
                    class="flex items-center gap-2.5 rounded-field px-3 py-2 text-sm font-medium text-base-content/90 transition hover:bg-base-300/70"
                  >
                    <Search class="h-4 w-4 text-base-content/50" />
                    Find similar
                  </a>
                  <button
                    type="button"
                    role="menuitem"
                    onclick={() => noteMenuOpen = !noteMenuOpen}
                    class="flex w-full items-center justify-between gap-2.5 rounded-field px-3 py-2 text-left text-sm font-medium text-base-content/90 transition hover:bg-base-300/70"
                  >
                    <span class="flex items-center gap-2.5">
                    <Pencil class={['h-4 w-4', detail.userNote ? 'text-primary' : 'text-base-content/50']} />
                      Note
                    </span>
                    {#if noteMenuOpen}
                      <ChevronUp class="h-3.5 w-3.5 text-base-content/50" />
                    {:else}
                      <ChevronDown class="h-3.5 w-3.5 text-base-content/50" />
                    {/if}
                  </button>
                  {#if noteMenuOpen}
                  <div class="mt-1 rounded-field border-[length:var(--border)] border-base-content/20 bg-base-200/45 p-3">
                      <TargetNotePanel
                        targetType="video"
                        targetId={mediaGuid}
                        targetLabel="Video"
                        initialNote={detail.userNote ?? null}
                        embedded
                        initialOpen
                        onChange={(note) => {
                          if (detail) {
                            detail = { ...detail, userNote: note };
                          }
                        }}
                      />
                    </div>
                  {/if}
                </div>
              {/if}
            </div>
          </div>
        </div>

      {#key detail.mediaGuid}
        <TargetTags target="videos" id={detail.mediaGuid}>
          {#snippet actionRow(manageTags)}
            <div class="flex flex-wrap items-center gap-2 sm:justify-end" role="group" aria-label="Personal video actions">
              <ScheduleViewing {mediaGuid} title={detail?.title ?? 'Scheduled video'} />
              <VideoBookmarks mediaGuid={mediaGuid} positionSeconds={livePosition} onSeek={(seconds) => player?.seekTo(seconds)} />
              <VideoActions {mediaGuid} watchControls />
              {@render manageTags()}
              {#if segments.length}
                <button type="button" class="btn btn-sm btn-neutral text-xs" aria-expanded={chaptersOpen} onclick={() => chaptersOpen = !chaptersOpen}>
                  <ListVideo class="h-4 w-4" />
                  Chapters
                </button>
              {/if}
              <button type="button" class="btn btn-sm btn-neutral text-xs" aria-pressed={audioOnly} onclick={toggleAudioOnly}>
                {#if audioOnly}<Video class="h-4 w-4" />{:else}<Headphones class="h-4 w-4" />{/if}
                {audioOnly ? 'Return to video' : 'Audio only'}
              </button>
              <button type="button" class="btn btn-sm btn-neutral text-xs" onclick={copyTimestamp}>
                <Link2 class="h-4 w-4" />
                Copy timestamp link
              </button>
              <button type="button" class="btn btn-sm btn-neutral text-xs" aria-pressed={privateViewing} onclick={togglePrivateViewing}>
                {#if privateViewing}<EyeOff class="h-4 w-4" />{:else}<Eye class="h-4 w-4" />{/if}
                Private viewing {privateViewing ? 'on' : 'off'}
              </button>
              {#if shareStatus}<span role="status" class="text-xs">{shareStatus}</span>{/if}
            </div>
            {#if chaptersOpen && segments.length}
              <section class="rounded-box border border-base-300 p-2" aria-label="Chapters">
                <ol class="max-h-72 space-y-1 overflow-auto">
                  {#each segments as chapter}
                    <li>
                      <button
                        type="button"
                        class="btn btn-sm btn-ghost h-auto min-h-9 w-full justify-start gap-3 px-3 py-1.5 text-left"
                        onclick={() => seekToChapter(chapter.start)}
                        disabled={!player}
                      >
                        <span class="w-16 shrink-0 font-mono text-xs tabular-nums text-base-content/70">{formatDuration(Math.floor(chapter.start)) ?? '0:00'}</span>
                        <span>{chapter.title}</span>
                      </button>
                    </li>
                  {/each}
                </ol>
              </section>
            {/if}
          {/snippet}
        </TargetTags>
      {/key}

      <div class="mt-4 rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-5">
        <div class="flex flex-wrap items-center gap-x-3 gap-y-1 text-sm font-semibold text-base-content/80">
          {#if formatViews(detail.viewCount)}<span>{formatViews(detail.viewCount)}</span>{/if}
          {#if formatRelativeDate(detail.releaseDate)}<span class="text-base-content/50">·</span><span>{formatRelativeDate(detail.releaseDate)}</span>{/if}
            {#if detail.likeCount != null}
            <span class="inline-flex items-center gap-1 text-base-content/60" title="Provider likes at download time">
                <ThumbsUp class="h-3.5 w-3.5" />
                {formatCount(detail.likeCount) ?? detail.likeCount.toLocaleString()}
              </span>
            {/if}
            {#if detail.dislikeCount != null}
            <span class="inline-flex items-center gap-1 text-base-content/50" title="Provider dislikes at download time">
                <ThumbsDown class="h-3.5 w-3.5" />
                {formatCount(detail.dislikeCount) ?? detail.dislikeCount.toLocaleString()}
              </span>
            {/if}
            {#each detail.tags.slice(0, 6) as tag}
            <span class="rounded-full bg-base-300/80 px-2.5 py-0.5 text-xs font-medium text-base-content/60">
              #{tag}
            </span>
            {/each}
          </div>
          {#if detail.description}
            <p
              class={[
                'mt-3 whitespace-pre-line text-sm leading-6 text-base-content/60',
                !descriptionExpanded && 'line-clamp-3'
              ]}
          >
            {detail.description}
          </p>
            <button
              type="button"
              onclick={() => descriptionExpanded = !descriptionExpanded}
              class="mt-2 flex items-center gap-1 text-xs font-semibold text-base-content/50 transition hover:text-base-content/80"
            >
              {descriptionExpanded ? 'Show less' : 'Show more'} 
              {#if descriptionExpanded}
                <ChevronUp class="h-3 w-3" />
              {:else}
                <ChevronDown class="h-3 w-3" />
              {/if}
            </button>
          {/if}
        </div>

      <section class="mt-4 rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40" aria-label="Media metadata">
        <div class="flex gap-1 border-b border-base-300/80 p-2" role="tablist" aria-label="Metadata sections">
            <button
              type="button"
              role="tab"
              aria-selected={metaTab === 'details'}
              onclick={() => metaTab = 'details'}
              class={[
                'rounded-field px-4 py-2 text-xs font-semibold transition',
                metaTab === 'details'
                  ? 'bg-primary/15 text-primary'
                  : 'text-base-content/50 hover:bg-base-300/70 hover:text-base-content/80'
              ]}
          >
            Details
          </button>
            <button
              type="button"
              role="tab"
              aria-selected={metaTab === 'technical'}
              onclick={openTechnicalTab}
              class={[
                'rounded-field px-4 py-2 text-xs font-semibold transition',
                metaTab === 'technical'
                  ? 'bg-primary/15 text-primary'
                  : 'text-base-content/50 hover:bg-base-300/70 hover:text-base-content/80'
              ]}
          >
            Technical
          </button>
          </div>

          {#if metaTab === 'details'}
            <div class="space-y-5 p-5">
              {#if detailRows.length > 0}
              <dl class="grid grid-cols-1 gap-x-6 gap-y-2 text-sm sm:grid-cols-2">
                  {#each detailRows as row (row.label)}
                    <div class="flex min-w-0 gap-2">
                      <dt class="w-32 shrink-0 text-base-content/50">{row.label}</dt>
                    <dd class="min-w-0 flex-1 truncate text-base-content/80">
                        {#if row.href}
                          <a
                            href={row.href}
                            target="_blank"
                            rel="noopener noreferrer"
                            class="text-primary hover:underline"
                        >
                          {row.value}
                        </a>
                        {:else}
                          {row.value}
                        {/if}
                      </dd>
                    </div>
                  {/each}
                </dl>
              {/if}

              {#if detail.series}
                <div>
                <h3 class="text-xs font-bold uppercase tracking-[0.08em] text-base-content/50">Series</h3>
                  <p class="mt-1.5 text-sm text-base-content/80">{seriesSummary(detail.series)}</p>
                </div>
              {/if}

              {#if detail.music}
                <div>
                <h3 class="text-xs font-bold uppercase tracking-[0.08em] text-base-content/50">Music</h3>
                  <p class="mt-1.5 text-sm text-base-content/80">{musicSummary(detail.music)}</p>
                </div>
              {/if}

              {#each [
              { label: 'Tags', values: detail.tags, prefix: '#', chip: 'bg-base-300/80 text-base-content/60' },
              { label: 'Categories', values: detail.categories, prefix: '', chip: 'bg-primary/10 text-primary' },
              { label: 'Genres', values: detail.genres, prefix: '', chip: 'bg-secondary/10 text-secondary' },
              { label: 'Cast', values: detail.cast, prefix: '', chip: 'bg-base-300/80 text-base-content/60' },
              { label: 'Artists', values: detail.artists, prefix: '', chip: 'bg-base-300/80 text-base-content/60' },
              { label: 'Album artists', values: detail.albumArtists, prefix: '', chip: 'bg-base-300/80 text-base-content/60' }
              ] as group (group.label)}
                {#if group.values.length > 0}
                  <div>
                  <h3 class="text-xs font-bold uppercase tracking-[0.08em] text-base-content/50">{group.label}</h3>
                    <div class="mt-1.5 flex flex-wrap gap-1.5">
                      {#each group.values as value}
                      <span class={`rounded-full px-2.5 py-0.5 text-xs font-medium ${group.chip}`}>
                        {group.prefix}{value}
                      </span>
                      {/each}
                    </div>
                  </div>
                {/if}
              {/each}

            </div>
          {:else}
            <div class="space-y-5 p-5">
              {#if technicalError}
                <p class="text-sm text-base-content/50">{technicalError}</p>
              {:else if !technical}
              <div class="flex justify-center py-4">
                <span class="loading loading-spinner loading-sm"></span>
              </div>
              {:else}
                {#if technical.format}
                <dl class="grid grid-cols-1 gap-x-6 gap-y-2 text-sm sm:grid-cols-2">
                    <div class="flex gap-2">
                      <dt class="w-32 shrink-0 text-base-content/50">Container</dt>
                      <dd class="min-w-0 text-base-content/80">{technical.format.formatLongNames}</dd>
                    </div>
                    {#if formatTicks(technical.format.durationTicks)}
                      <div class="flex gap-2">
                        <dt class="w-32 shrink-0 text-base-content/50">Duration</dt>
                        <dd class="text-base-content/80">{formatTicks(technical.format.durationTicks)}</dd>
                      </div>
                    {/if}
                    {#if formatBitRate(technical.format.bitRate)}
                      <div class="flex gap-2">
                        <dt class="w-32 shrink-0 text-base-content/50">Overall bitrate</dt>
                        <dd class="text-base-content/80">{formatBitRate(technical.format.bitRate)}</dd>
                      </div>
                    {/if}
                    <div class="flex gap-2">
                      <dt class="w-32 shrink-0 text-base-content/50">Streams</dt>
                      <dd class="text-base-content/80">{technical.format.streamCount}</dd>
                    </div>
                  </dl>
                {/if}

                {#if technical.streams.length > 0}
                  <div>
                  <h3 class="text-xs font-bold uppercase tracking-[0.08em] text-base-content/50">Streams</h3>
                    <ul class="mt-2 space-y-2">
                      {#each technical.streams as stream}
                      <li class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 px-4 py-3">
                          <p class="flex flex-wrap items-center gap-2 text-xs">
                          <span class="rounded-full bg-base-300 px-2 py-0.5 font-semibold uppercase tracking-wide text-base-content/80">
                            {stream.streamType}
                          </span>
                            {#if stream.isPrimary}
                            <span class="rounded-full bg-primary/15 px-2 py-0.5 font-semibold text-primary">Primary</span>
                            {/if}
                          <span class="font-semibold text-base-content/80" title={stream.codecLongName}>{stream.codecName}</span>
                          </p>
                          {#if streamSummary(stream)}
                            <p class="mt-1 text-xs text-base-content/50">{streamSummary(stream)}</p>
                          {/if}
                        </li>
                      {/each}
                    </ul>
                  </div>
                {/if}

                {#if technical.chapters.length > 0}
                  <div>
                  <h3 class="text-xs font-bold uppercase tracking-[0.08em] text-base-content/50">Chapters</h3>
                    <ul class="mt-2 space-y-1">
                      {#each technical.chapters as chapter}
                        <li class="flex gap-3 text-sm">
                          <button
                            type="button"
                            class="w-16 shrink-0 rounded text-left font-mono text-xs leading-6 text-primary transition hover:text-primary hover:underline focus:outline-none focus:ring-2 focus:ring-primary/60"
                            title={`Jump to ${formatTicks(chapter.startTicks) ?? '0:00'}`}
                            onclick={() => seekToChapter(ticksToSeconds(chapter.startTicks))}
                        >
                          {formatTicks(chapter.startTicks) ?? '0:00'}
                        </button>
                          <span class="min-w-0 truncate text-base-content/80">{chapter.title}</span>
                        </li>
                      {/each}
                    </ul>
                  </div>
                {/if}

                {#if !technical.format && technical.streams.length === 0 && technical.chapters.length === 0}
                  <p class="text-sm text-base-content/50">No technical metadata was archived for this video.</p>
                {/if}
              {/if}
            </div>
          {/if}
        </section>

        <section class="mt-8" aria-label="Comments">
        <h2 class="text-lg font-bold text-base-content">
          {commentTotal > 0 ? `${commentTotal} comments` : 'Comments'}
        </h2>

          {#if commentThreads.length === 0}
            <p class="mt-4 text-sm text-base-content/50">No comments were archived for this video.</p>
          {:else}
            <div class="mt-5 space-y-6">
              {#each commentThreads as comment (comment.commentId)}
                <WatchComment comment={comment} />
              {/each}
            </div>

          {/if}
        </section>
      {:else if !loadError}
      <div class="mt-10 flex justify-center">
        <span class="loading loading-spinner loading-sm"></span>
      </div>
      {/if}
    {/if}
  </section>

  <aside class={focusMode ? 'min-h-0' : ''} aria-label={chatAvailable ? 'Chat and up next' : 'Up next'}>
    {#if focusMode}
      <ChatReplayPanel
        mediaGuid={mediaGuid}
        positionSeconds={livePosition}
        heightPx={null}
        fillHeight
        onSeek={(seconds) => player?.seekTo(seconds)}
      />
    {:else}
      {#if chatAvailable}
        <div role="tablist" class="mb-5 grid grid-cols-2 gap-2">
          <button
            type="button"
            role="tab"
            aria-selected={sidebarTab === 'chat'}
            class={[
              'btn btn-sm text-xs',
              sidebarTab === 'chat' ? 'btn-primary' : 'btn-neutral'
            ]}
            onclick={() => sidebarTab = 'chat'}
          >Chat</button>

          <button
            type="button"
            role="tab"
            aria-selected={sidebarTab === 'upNext'}
            class={[
              'btn btn-sm text-xs',
              sidebarTab === 'upNext' ? 'btn-primary' : 'btn-neutral'
            ]}
            onclick={() => sidebarTab = 'upNext'}
          >Up next</button>
        </div>

        {#if sidebarTab === 'chat'}
          <ChatReplayPanel
            mediaGuid={mediaGuid}
            positionSeconds={livePosition}
            heightPx={sidebarHeightPx}
            onSeek={(seconds) => player?.seekTo(seconds)}
          />
        {/if}
      {/if}

      {#if !chatAvailable || sidebarTab === 'upNext'}
        {#if userListId || platformListId}
          <div class="mb-6">
            {#key `${userListId ?? platformListId}`}
              <PlaylistPanel
                mediaGuid={mediaGuid}
                playlistId={userListId ?? platformListId ?? ''}
                kind={userListId ? 'user' : 'platform'}
                onEntriesChange={(guids) => playlistGuids = guids}
              />
            {/key}
          </div>
        {/if}

    <div class="mb-5 flex items-center justify-between gap-3 rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 px-4 py-3">
          <span class="text-sm font-semibold text-base-content/80">Autoplay</span>
          <input
            type="checkbox"
            class="toggle toggle-primary"
            bind:checked={autoplayEnabled}
            onchange={(event) => { if (!event.currentTarget.checked) cancelNext(); }}
            aria-label="Autoplay"
            title="Autoplay - play the next video when this one ends"
          />
        </div>

    <h2 class="text-sm font-bold uppercase tracking-[0.08em] text-base-content/50">Up next</h2>
        <ul class="mt-4 space-y-4">
          {#each visibleUpNext as card (card.mediaGuid)}
            <li>
          <a href={`/watch/${card.mediaGuid}`} class="group flex gap-3 rounded-box focus-visible:outline-offset-4">
                <span
                  class={`relative block aspect-video w-40 shrink-0 overflow-hidden rounded-box bg-gradient-to-br ${accentFor(card.mediaGuid)} shadow-lg shadow-black/20`}
                >
              <span class="absolute left-1/2 top-1/2 -translate-x-1/2 -translate-y-1/2 text-xl font-black text-base-content/30">
                {initialsFor(card.account.accountName)}
              </span>
                  {#if thumbnailUrl(card)}
                    <img
                      src={thumbnailUrl(card)}
                      alt=""
                      loading="lazy"
                      decoding="async"
                      class="absolute inset-0 h-full w-full object-cover"
                      onerror={hideBrokenImage}
                    />
                  {/if}
                  {#if formatDuration(card.durationSeconds)}
                <span class="absolute bottom-1.5 right-1.5 rounded-field bg-neutral px-1.5 py-0.5 text-[10px] font-semibold text-neutral-content">
                  {formatDuration(card.durationSeconds)}
                </span>
                  {/if}
                </span>
                <span class="min-w-0">
              <span class="line-clamp-2 text-sm font-semibold leading-snug text-base-content/90 group-hover:text-base-content">
                {card.title}
              </span>
              <span class="mt-1 block truncate text-xs text-base-content/50">{channelDisplayName(card.account)}</span>
                  {#if upNextMeta(card)}
                <span class="mt-0.5 block truncate text-xs text-base-content/40">{upNextMeta(card)}</span>
                  {/if}
                </span>
              </a>
            </li>
          {:else}
            <li class="text-sm text-base-content/40">Nothing else on the server yet.</li>
          {/each}
        </ul>
      {/if}
    {/if}
  </aside>
</div>
