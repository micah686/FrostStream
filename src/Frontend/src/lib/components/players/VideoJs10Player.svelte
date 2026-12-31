<script module lang="ts">
  export interface PlaybackSnapshot {
    position: number | null;
    playing: boolean;
    volume: number;
    muted: boolean;
    rate: number;
  }

  export interface TextTrackSource {
    src: string;
    srclang: string;
    label: string;
    kind?: 'subtitles' | 'captions';
    /** ASS/SSA tracks stay in the native Video.js captions menu but render through JASSUB. */
    renderer?: 'native' | 'jassub';
    sourceUrl?: string | null;
  }
</script>

<script lang="ts">
  import { onMount, tick, type Snippet } from 'svelte';
  import { playbackPreferences, preferredTrack, sponsorAction, sponsorColor, type TimelineSegment } from '#lib/playbackPreferences.svelte.js';
  import { chapterVtt } from './chapterTrack.js';
  import { Music2 } from '@lucide/svelte';
  import { createPlaybackAccounting } from '#lib/playbackAccounting.js';
  import type JASSUB from 'jassub';
  import type { HlsJsVideoElement } from '@videojs/html/media/hlsjs-video';

  type PlayerVideo = HTMLVideoElement | HlsJsVideoElement;

  const REPEAT_ICON =
    '<svg class="media-icon" viewBox="0 0 24 24" fill="none" aria-hidden="true"><path stroke="currentColor" stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="m16 10 3-3m0 0-3-3m3 3H5v3m3 4-3 3m0 0 3 3m-3-3h14v-3" /></svg>';
  const SHUFFLE_ICON =
    '<svg class="media-icon" viewBox="0 0 24 24" fill="none" aria-hidden="true"><path stroke="currentColor" stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M13.484 9.166 15 7h5m0 0-3-3m3 3-3 3M4 17h4l1.577-2.253M4 7h4l7 10h5m0 0-3 3m3-3-3-3" /></svg>';
  const FOCUS_ICON =
    '<svg class="media-icon" viewBox="0 0 24 24" fill="none" aria-hidden="true"><path stroke="currentColor" stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M7 21h10"/><rect width="20" height="14" x="2" y="3" rx="2" stroke="currentColor" stroke-linecap="round" stroke-linejoin="round" stroke-width="2"/></svg>';

  let {
    src,
    hls = false,
    audioOnly = false,
    restorePlayback = null,
    poster = null,
    tracks = [],
    startTime = null,
    loop = false,
    autoplay = false,
    repeatEnabled = false,
    shuffleEnabled = false,
    focusAvailable = false,
    focusActive = false,
    onToggleRepeat = undefined,
    onToggleShuffle = undefined,
    onToggleFocus = undefined,
    onFocusToFullscreen = undefined,
    onProgress = undefined,
    onEnded = undefined,
    onPlaybackStalled = undefined,
    activityMediaGuid = null,
    privateViewing = false,
    timeline = [],
    onVerticalNavigate = undefined,
    onAudioCapability = undefined,
    overlay = undefined
  }: {
    src: string;
    hls?: boolean;
    audioOnly?: boolean;
    restorePlayback?: PlaybackSnapshot | null;
    poster?: string | null;
    tracks?: TextTrackSource[];
    /** Initial playback position in seconds, applied once when metadata loads. */
    startTime?: number | null;
    /** Replay the same video when it ends (repeat mode). */
    loop?: boolean;
    /** Start playback as soon as the media can play. */
    autoplay?: boolean;
    /** Current state of the watch page's repeat mode. */
    repeatEnabled?: boolean;
    /** Current state of the watch page's shuffle mode. */
    shuffleEnabled?: boolean;
    /** Shows the media-and-chat focus control when this archive has a chat replay. */
    focusAvailable?: boolean;
    /** Whether the watch page is currently in media-and-chat focus mode. */
    focusActive?: boolean;
    /** Toggles the watch page's repeat mode. */
    onToggleRepeat?: () => void;
    /** Toggles the watch page's shuffle mode. */
    onToggleShuffle?: () => void;
    onToggleFocus?: () => void;
    /** Releases a parent-owned focus fullscreen before this player claims normal fullscreen. */
    onFocusToFullscreen?: () => Promise<void>;
    onProgress?: (positionSeconds: number, durationSeconds: number | null) => void;
    onEnded?: () => void;
    onPlaybackStalled?: () => void;
    activityMediaGuid?: string | null;
    privateViewing?: boolean;
    timeline?: TimelineSegment[];
    onVerticalNavigate?: (direction: -1 | 1) => void;
    onAudioCapability?: (nativeSelection: boolean) => void;
    overlay?: Snippet;
  } = $props();

  // The custom elements touch browser globals at import time, so registration is client-only.
  let ready = $state(false);
  let startTimeApplied = false;
  let skinElement = $state<HTMLElement | null>(null);
  let videoElement = $state<PlayerVideo | null>(null);
  let repeatButton: HTMLButtonElement | null = null;
  let shuffleButton: HTMLButtonElement | null = null;
  let focusButton: HTMLButtonElement | null = null;
  let fullscreenButton: HTMLElement | null = null;
  let assRenderer: JASSUB | null = null;
  let assRendererTrackUrl: string | null = null;
  let trackCleanup: (() => void) | undefined;
  let captionPreferenceApplied = '';
  let audioPreferenceApplied = '';
  let captionStyleRevision = 0;
  let baseAssStyles: Awaited<ReturnType<JASSUB['renderer']['getStyles']>> = [];
  const cueLines = new WeakMap<VTTCue, VTTCue['line']>();
  let markerDuration = $state(0);
  let chapterTrackUrl = $state<string | null>(null);
  let activeSegment = $state<TimelineSegment>();
  let undoTarget = $state<{ segment: TimelineSegment; position: number; savedSeconds: number }>();
  let bypass: TimelineSegment | undefined;
  let undoTimer: ReturnType<typeof setTimeout> | undefined;
  let touchStart: { x: number; y: number; id: number } | undefined;
  let fullscreenClickCleanup: (() => void) | null = null;
  let completingFocusFullscreenHandoff = false;
  let stallTimer: ReturnType<typeof setTimeout> | null = null;

  let accounting: ReturnType<typeof createPlaybackAccounting> | undefined;

  $effect(() => {
    if (privateViewing) accounting?.reset();
  });

  onMount(() => {
    if (activityMediaGuid) accounting = createPlaybackAccounting(activityMediaGuid, () => privateViewing);
    void initializePlayer();
    return () => {
      finishSkip();
      accounting?.destroy();
      stopProgressLoop();
      clearStallTimer();
      trackCleanup?.();
      clearTimeout(undoTimer);
      fullscreenClickCleanup?.();
      void destroyAssRenderer();
    };
  });

  // `timeupdate` only fires ~4 times a second, so consumers that render against the playhead (the
  // live chat replay) would advance in ~250ms clumps. While playing, report every frame instead.
  let progressFrame: number | null = null;

  function startProgressLoop() {
    if (progressFrame !== null) {
      return;
    }
    const step = () => {
      const video = videoElement;
      if (!video || video.paused || video.ended) {
        progressFrame = null;
        return;
      }
      onProgress?.(video.currentTime, videoDuration(video));
      progressFrame = requestAnimationFrame(step);
    };
    progressFrame = requestAnimationFrame(step);
  }

  function stopProgressLoop() {
    if (progressFrame !== null) {
      cancelAnimationFrame(progressFrame);
      progressFrame = null;
    }
  }

  function clearStallTimer() {
    if (stallTimer !== null) {
      clearTimeout(stallTimer);
      stallTimer = null;
    }
  }

  function watchForStall() {
    clearStallTimer();
    if (!videoElement?.paused) {
      stallTimer = setTimeout(() => {
        stallTimer = null;
        onPlaybackStalled?.();
      }, 12000);
    }
  }

  async function initializePlayer() {
    await Promise.all([
      import('@videojs/html/video/player'),
      import('@videojs/html/video/skin'),
      ...(hls ? [import('@videojs/html/media/hlsjs-video')] : [])
    ]);
    ready = true;
    await tick();
    addPlaybackModeControls();
    addFocusModeControl();
    interceptFocusFullscreenHandoff();
    bindTracks();
  }

  function nativeVideo(): HTMLVideoElement | null {
    const video = videoElement;
    return video instanceof HTMLVideoElement ? video : video?.shadowRoot?.querySelector('video') ?? null;
  }

  function bindTracks() {
    const video = videoElement;
    const native = nativeVideo();
    if (!video || !native) return;

    const cueStyle = document.createElement('style');
    cueStyle.textContent = `:host([data-caption-appearance]) video::cue {
      font-family: var(--fs-caption-font);
      font-size: var(--fs-caption-size);
      color: var(--fs-caption-color);
      background-color: var(--fs-caption-background);
    }`;
    if (video !== native) video.shadowRoot?.append(cueStyle);

    const onCaptions = () => {
      applyPreferredCaptions();
      void syncAssRenderer();
      positionCues();
    };
    const audio = getAudioTracks();
    const onAudio = () => queueMicrotask(applyPreferredAudio);
    native.textTracks.addEventListener('change', onCaptions);
    native.textTracks.addEventListener('addtrack', onCaptions);
    audio?.addEventListener('addtrack', onAudio);
    audio?.addEventListener('change', onAudio);
    trackCleanup = () => {
      native.textTracks.removeEventListener('change', onCaptions);
      native.textTracks.removeEventListener('addtrack', onCaptions);
      audio?.removeEventListener('addtrack', onAudio);
      audio?.removeEventListener('change', onAudio);
      cueStyle.remove();
    };
    onCaptions();
    applyPreferredAudio();
  }

  function applyPreferredCaptions() {
    const native = nativeVideo();
    const language = playbackPreferences.subtitleLanguage;
    if (!native || !language || captionPreferenceApplied === language) return;
    const candidates = Array.from(native.querySelectorAll('track')).filter(track => track.kind === 'captions' || track.kind === 'subtitles');
    const preferred = preferredTrack(candidates, language, track => track.srclang);
    if (!preferred) return;
    captionPreferenceApplied = language;
    for (const track of candidates) track.track.mode = track === preferred ? 'showing' : 'disabled';
  }

  function getAudioTracks() {
    return (videoElement as (PlayerVideo & { audioTracks?: {
      length: number;
      [index: number]: { language: string; enabled: boolean };
      addEventListener(type: string, listener: () => void): void;
      removeEventListener(type: string, listener: () => void): void;
    } }) | null)?.audioTracks;
  }

  export function isPlaying() {
    return videoElement?.paused === false && !videoElement.ended;
  }

  export function playbackSnapshot(): PlaybackSnapshot | null {
    const video = videoElement;
    if (!video) return null;
    return {
      position: video.readyState >= 1 ? video.currentTime : null,
      playing: isPlaying() || (video.readyState < 1 && autoplay),
      volume: video.volume,
      muted: video.muted,
      rate: video.playbackRate
    };
  }

  function applyPreferredAudio() {
    const list = getAudioTracks();
    const language = playbackPreferences.audioLanguage;
    if (!list || !language || audioPreferenceApplied === language) return;
    const available = Array.from(list);
    const preferred = preferredTrack(available, language, track => track.language);
    if (!preferred) return;
    audioPreferenceApplied = language;
    preferred.enabled = true;
    for (const track of available) if (track !== preferred) track.enabled = false;
  }

  function positionCues() {
    const video = nativeVideo();
    if (!video || typeof VTTCue === 'undefined') return;
    const position = playbackPreferences.customSubtitles ? playbackPreferences.subtitlePosition : 'original';
    for (const track of Array.from(video.textTracks)) {
      if (track.mode !== 'showing') continue;
      for (const cue of Array.from(track.activeCues ?? [])) {
        if (!(cue instanceof VTTCue)) continue;
        if (!cueLines.has(cue)) cueLines.set(cue, cue.line);
        const line = position === 'top' ? 1 : position === 'bottom' ? -2 : cueLines.get(cue)!;
        if (cue.line !== line) cue.line = line;
      }
    }
  }

  async function applyAssStyle(renderer: JASSUB) {
    const revision = ++captionStyleRevision;
    const settings = { ...playbackPreferences };
    const abgr = (hex: string, alpha: number) => Number.parseInt(
      alpha.toString(16).padStart(2, '0') + hex.slice(5, 7) + hex.slice(3, 5) + hex.slice(1, 3), 16);
    try {
      for (const [index, style] of baseAssStyles.entries()) {
        if (revision !== captionStyleRevision || assRenderer !== renderer) return;
        const alignment = ((style.Alignment - 1) % 3) + 1;
        await renderer.renderer.setStyle(settings.customSubtitles ? {
          ...style,
          FontName: settings.subtitleFont === 'serif' ? 'serif' : settings.subtitleFont === 'monospace' ? 'monospace' : 'sans-serif',
          FontSize: style.FontSize * settings.subtitleSize / 100,
          PrimaryColour: abgr(settings.subtitleColor, 0),
          SecondaryColour: abgr(settings.subtitleColor, 0),
          BackColour: abgr(settings.subtitleBackground, Math.round(255 * (1 - settings.subtitleOpacity / 100))),
          OutlineColour: abgr(settings.subtitleBackground, Math.round(255 * (1 - settings.subtitleOpacity / 100))),
          BorderStyle: 3,
          Shadow: 0,
          Alignment: settings.subtitlePosition === 'top' ? alignment + 6
            : settings.subtitlePosition === 'bottom' ? alignment : style.Alignment
        } : style, index);
      }
    } catch {
      // A track can be deselected while its worker is applying styles.
    }
  }

  async function destroyAssRenderer() {
    const renderer = assRenderer;
    assRenderer = null;
    assRendererTrackUrl = null;
    baseAssStyles = [];
    ++captionStyleRevision;
    if (renderer) await renderer.destroy();
  }

  async function syncAssRenderer() {
    const video = nativeVideo();
    if (!video) return;

    const selected = Array.from(video.querySelectorAll<HTMLTrackElement>('track[data-caption-renderer="jassub"]'))
      .find((track) => track.track.mode === 'showing');
    const sourceUrl = selected?.src ?? null;
    if (sourceUrl === assRendererTrackUrl) return;

    // Set the pending source before loading the renderer to avoid duplicate workers
    // when Video.js emits multiple track events for a single selection.
    const previous = destroyAssRenderer();
    assRendererTrackUrl = sourceUrl;
    await previous;
    if (!sourceUrl || assRendererTrackUrl !== sourceUrl) return;

    try {
      const { default: JASSUBRenderer } = await import('jassub');
      // Keep the browser's selected text track "showing" so Video.js's existing captions menu
      // continues to display the selected language. JASSUB draws the ASS/SSA source above it.
      const renderer = new JASSUBRenderer({
        video,
        subUrl: sourceUrl,
        // Fetch a missing subtitle font from Google Fonts when it is not embedded or installed.
        queryFonts: 'localandremote'
      });
      await renderer.ready;
      if (!selected || nativeVideo() !== video || selected.track.mode !== 'showing' || assRendererTrackUrl !== sourceUrl) {
        await renderer.destroy();
        return;
      }
      const styles = await renderer.renderer.getStyles();
      if (assRendererTrackUrl !== sourceUrl || nativeVideo() !== video) {
        await renderer.destroy();
        return;
      }
      baseAssStyles = styles;
      assRenderer = renderer;
      void applyAssStyle(renderer);
    } catch {
      // Unsupported browsers retain the normal captions-menu selection; the renderer simply
      // remains unavailable instead of interrupting video playback.
    }
  }

  $effect(() => {
    tracks;
    playbackPreferences.subtitleLanguage;
    playbackPreferences.audioLanguage;
    if (ready) void tick().then(() => {
      applyPreferredCaptions();
      applyPreferredAudio();
      void syncAssRenderer();
    });
  });

  $effect(() => {
    const { customSubtitles, subtitleFont, subtitleSize, subtitleColor, subtitleBackground,
      subtitleOpacity, subtitlePosition } = playbackPreferences;
    const element = skinElement;
    const video = videoElement;
    if (!element || !video) return;
    video.toggleAttribute('data-caption-appearance', customSubtitles);
    for (const [name, value] of Object.entries({
      font: subtitleFont, size: `${subtitleSize}%`, color: subtitleColor,
      background: `color-mix(in srgb, ${subtitleBackground} ${subtitleOpacity}%, transparent)`
    })) {
      if (customSubtitles) element.style.setProperty(`--fs-caption-${name}`, value);
      else element.style.removeProperty(`--fs-caption-${name}`);
    }
    void subtitlePosition;
    positionCues();
    if (assRenderer) void applyAssStyle(assRenderer);
  });

  function addPlaybackModeControls() {
    const controls = skinElement?.shadowRoot?.querySelector('.media-button-group');
    const playButton = controls?.querySelector('media-play-button');
    if (!controls || !playButton || repeatButton || shuffleButton) return;

    const repeatControl = createPlaybackModeButton(
      'Repeat',
      REPEAT_ICON,
      'R',
      () => onToggleRepeat?.()
    );
    const shuffleControl = createPlaybackModeButton(
      'Shuffle',
      SHUFFLE_ICON,
      'S',
      () => onToggleShuffle?.()
    );

    // The packaged skin places the backward seek control directly after play/pause.
    playButton.insertAdjacentElement('afterend', shuffleControl.button);
    shuffleControl.button.insertAdjacentElement('afterend', shuffleControl.tooltip);
    shuffleControl.tooltip.setAttribute('aria-hidden', 'true');
    playButton.insertAdjacentElement('afterend', repeatControl.button);
    repeatControl.button.insertAdjacentElement('afterend', repeatControl.tooltip);
    repeatControl.tooltip.setAttribute('aria-hidden', 'true');

    repeatButton = repeatControl.button;
    shuffleButton = shuffleControl.button;
  }

  function addFocusModeControl() {
    // PiP and fullscreen live in the trailing control group. Keeping focus there makes it the
    // second-to-last control: immediately after PiP and immediately before fullscreen.
    const controls = skinElement?.shadowRoot?.querySelector('.media-button-group:last-child');
    if (!controls || focusButton || !focusAvailable) return;

    const focusControl = createPlaybackModeButton(
      'Theater Mode',
      FOCUS_ICON,
      'T',
      () => onToggleFocus?.()
    );
    const pipButton = controls.querySelector('media-pip-button');
    fullscreenButton = controls.querySelector('media-fullscreen-button');
    if (pipButton) {
      pipButton.insertAdjacentElement('afterend', focusControl.button);
      focusControl.button.insertAdjacentElement('afterend', focusControl.tooltip);
    } else if (fullscreenButton) {
      fullscreenButton.insertAdjacentElement('beforebegin', focusControl.button);
      focusControl.button.insertAdjacentElement('afterend', focusControl.tooltip);
    } else {
      controls.append(focusControl.button, focusControl.tooltip);
    }
    focusControl.tooltip.setAttribute('aria-hidden', 'true');
    focusButton = focusControl.button;
  }

  function interceptFocusFullscreenHandoff() {
    const root = skinElement?.shadowRoot;
    if (!root || fullscreenClickCleanup) return;

    const onClick = async (event: Event) => {
      if (!focusActive || completingFocusFullscreenHandoff) return;
      const fullscreenControl = event.composedPath().find(
        (node): node is Element => node instanceof Element && node.matches('media-fullscreen-button')
      );
      if (!fullscreenControl) return;

      // Video.js would otherwise attempt to fullscreen its skin while the focus container owns
      // fullscreen. Release focus first, then replay this click through Video.js so its internal
      // fullscreen state stays aligned with the browser (including its normal exit behavior).
      event.preventDefault();
      event.stopImmediatePropagation();
      await onFocusToFullscreen?.();
      await tick();
      completingFocusFullscreenHandoff = true;
      const videoJsControl = fullscreenControl as HTMLElement & {
        activate?: (state: unknown) => void;
        mediaState?: { value: unknown };
      };
      videoJsControl.activate?.(videoJsControl.mediaState?.value);
      queueMicrotask(() => {
        completingFocusFullscreenHandoff = false;
      });
    };
    root.addEventListener('click', onClick, true);
    fullscreenClickCleanup = () => root.removeEventListener('click', onClick, true);
  }

  function createPlaybackModeButton(
    label: string,
    icon: string,
    shortcut: string,
    onClick: () => void
  ): { button: HTMLButtonElement; tooltip: HTMLElement } {
    // `commandfor` resolves an element id. Labels such as "Theater Mode" need a token-safe id
    // (unlike the single-word Repeat/Shuffle labels) for Video.js's native hover popup to open.
    const tooltipId = `${label.toLowerCase().replace(/[^a-z0-9]+/g, '-')}-tooltip`;
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'media-button media-button--subtle media-button--icon';
    button.setAttribute('aria-label', label);
    button.setAttribute('commandfor', tooltipId);
    button.innerHTML = icon;
    button.addEventListener('click', onClick);
    const tooltip = document.createElement('media-tooltip');
    tooltip.id = tooltipId;
    tooltip.setAttribute('side', 'top');
    tooltip.className = 'media-surface media-tooltip';
    tooltip.innerHTML = `
      <media-tooltip-label>${label}</media-tooltip-label>
      <media-tooltip-shortcut class="media-tooltip__kbd">${shortcut}</media-tooltip-shortcut>
    `;
    return { button, tooltip };
  }

  $effect(() => {
    updatePlaybackModeButton(repeatButton, repeatEnabled);
    updatePlaybackModeButton(shuffleButton, shuffleEnabled);
    updatePlaybackModeButton(focusButton, focusActive);
  });

  $effect(() => {
    if (ready) addFocusModeControl();
  });

  function updatePlaybackModeButton(button: HTMLButtonElement | null, active: boolean) {
    if (!button) return;
    button.setAttribute('aria-pressed', String(active));
    button.style.color = active ? 'var(--media-color-primary, oklch(72% 0.16 250))' : '';
    button.style.backgroundColor = active ? 'color-mix(in oklch, currentColor 16%, transparent)' : '';
  }

  function videoDuration(video: PlayerVideo): number | null {
    return Number.isFinite(video.duration) && video.duration > 0 ? video.duration : null;
  }

  function applyStartTime(event: Event) {
    const video = event.currentTarget as PlayerVideo;
    if (!startTimeApplied) {
      const position = restorePlayback?.position ?? startTime;
      if (restorePlayback) {
        video.volume = restorePlayback.volume;
        video.muted = restorePlayback.muted;
        video.playbackRate = restorePlayback.rate;
      }
      if (position !== null && position >= 0) {
        const duration = videoDuration(video);
        video.currentTime = duration === null ? position : Math.min(position, duration);
      }
      startTimeApplied = true;
    }
    markerDuration = videoDuration(video) ?? 0;
    applyPreferredAudio();
    onAudioCapability?.(Boolean(getAudioTracks()));
  }

  function reportProgress(event: Event) {
    const video = event.currentTarget as PlayerVideo;
    onProgress?.(video.currentTime, videoDuration(video));
  }

  $effect(() => {
    const vtt = chapterVtt(timeline, markerDuration);
    const url = vtt ? URL.createObjectURL(new Blob([vtt], { type: 'text/vtt' })) : null;
    chapterTrackUrl = url;
    return () => { if (url) URL.revokeObjectURL(url); };
  });

  $effect(() => {
    const slider = skinElement?.shadowRoot?.querySelector('media-time-slider');
    const duration = markerDuration;
    if (!slider || duration <= 0) return;
    const layer = document.createElement('span');
    layer.setAttribute('aria-hidden', 'true');
    layer.dataset.sponsorTimeline = '';
    layer.style.cssText = 'position:absolute;inset:0;pointer-events:none;z-index:1';
    for (const segment of timeline) {
      const category = segment.category;
      if (!category || segment.start >= duration || sponsorAction(category) === 'ignore') continue;
      const marker = document.createElement('span');
      marker.dataset.timelineMarker = category;
      marker.style.cssText = 'position:absolute;top:50%;transform:translateY(-50%);height:5px;border-radius:2px;box-shadow:0 0 0 1px #0008';
      marker.style.backgroundColor = sponsorColor(category);
      marker.style.left = `${100 * segment.start / duration}%`;
      marker.style.width = `max(2px, ${100 * (Math.min(duration, segment.end) - segment.start) / duration}%)`;
      layer.append(marker);
    }
    if (layer.childElementCount) slider.append(layer);
    return () => layer.remove();
  });

  function inspectSegments(video: PlayerVideo, allowAutoSkip: boolean) {
    const position = video.currentTime;
    if (bypass && !video.seeking && (position < bypass.start - 0.1 || position >= bypass.end)) bypass = undefined;
    const candidates = timeline.filter(segment => segment.category && segment.category !== 'chapter'
      && segment.category !== 'poi_highlight' && sponsorAction(segment.category) !== 'ignore'
      && position >= segment.start && position < segment.end && !bypass);
    const automatic = candidates.find(segment => segment.category && sponsorAction(segment.category) === 'skip');
    activeSegment = candidates[0];
    if (allowAutoSkip && !video.paused && !video.seeking && automatic) skipSegment(automatic);
  }

  function skipSegment(segment: TimelineSegment) {
    const video = videoElement;
    if (!video || video.seeking || !(video.playbackRate > 0)) return;
    const position = video.currentTime;
    const target = Math.min(segment.end, videoDuration(video) ?? segment.end);
    if (position < segment.start || !Number.isFinite(target) || target <= position) return;
    const savedSeconds = (target - position) / video.playbackRate;
    video.currentTime = target;
    finishSkip();
    activeSegment = undefined;
    undoTarget = { segment, position, savedSeconds };
    undoTimer = setTimeout(finishSkip, 7000);
  }

  function finishSkip() {
    clearTimeout(undoTimer);
    if (undoTarget) accounting?.recordSkip(undoTarget.savedSeconds);
    undoTarget = undefined;
  }

  function undoSkip() {
    if (!undoTarget) return;
    bypass = undoTarget.segment;
    seekTo(undoTarget.position, false);
    undoTarget = undefined;
    clearTimeout(undoTimer);
  }

  function handleTouchStart(event: PointerEvent) {
    if (!onVerticalNavigate || event.pointerType !== 'touch' || !event.isPrimary) return;
    if (event.composedPath().some(node => node instanceof Element
        && node.matches('button, a, input, select, [role="slider"], [role="menu"], media-controls, media-time-slider'))) return;
    touchStart = { x: event.clientX, y: event.clientY, id: event.pointerId };
  }

  function handleTouchEnd(event: PointerEvent) {
    const start = touchStart;
    touchStart = undefined;
    if (!start || start.id !== event.pointerId) return;
    const y = event.clientY - start.y;
    const x = event.clientX - start.x;
    if (Math.abs(y) >= 48 && Math.abs(y) > 1.3 * Math.abs(x)) {
      event.preventDefault();
      onVerticalNavigate?.(y < 0 ? 1 : -1);
    }
  }

  function samplePlayback(event: Event) {
    const video = event.currentTarget as PlayerVideo;
    if (!video.paused && !video.seeking && !video.ended) {
      accounting?.sample(video.currentTime, video.playbackRate);
    }
  }

  export function seekTo(seconds: number, play = true) {
    const video = videoElement;
    if (!video || !Number.isFinite(seconds) || seconds < 0) return;

    const duration = videoDuration(video);
    video.currentTime = duration === null ? seconds : Math.min(seconds, duration);
    onProgress?.(video.currentTime, duration);

    if (play) {
      video.play().catch(() => {
        // If the browser blocks playback, the seek still succeeded.
      });
    }
  }
</script>

{#if ready}
  <video-player class="block h-full w-full" role="group" aria-label={audioOnly ? 'Audio playback' : 'Video playback'}
    style:touch-action={onVerticalNavigate ? 'pan-x' : undefined}
    onpointerdown={handleTouchStart} onpointerup={handleTouchEnd}
    onpointercancel={() => { touchStart = undefined; }}>
    <video-skin
      bind:this={skinElement}
      class="relative block h-full w-full"
      style="--media-border-radius: 1rem; --media-video-border-radius: 1rem;"
    >
      <!-- svelte-ignore a11y_media_has_caption — tracks are only present when captions were archived -->
      <svelte:element
        this={hls ? 'hlsjs-video' : 'video'}
        bind:this={videoElement}
        {src}
        poster={!audioOnly ? poster ?? undefined : undefined}
        playsinline
        preload="metadata"
        {loop}
        {autoplay}
        class="h-full w-full"
        onloadedmetadata={applyStartTime}
        ondurationchange={(event) => markerDuration = videoDuration(event.currentTarget as PlayerVideo) ?? 0}
        ontimeupdate={(event) => {
          const video = event.currentTarget as PlayerVideo;
          samplePlayback(event);
          inspectSegments(video, true);
          positionCues();
          reportProgress(event);
          watchForStall();
        }}
        onplay={watchForStall}
        onwaiting={() => {
          accounting?.reset();
          watchForStall();
        }}
        onseeking={() => accounting?.reset()}
        onratechange={() => accounting?.reset()}
        onplaying={(event) => {
          samplePlayback(event);
          clearStallTimer();
          startProgressLoop();
        }}
        onerror={() => onPlaybackStalled?.()}
        onseeked={(event) => {
          inspectSegments(event.currentTarget as PlayerVideo, false);
          reportProgress(event);
        }}
        onpause={(event) => {
          accounting?.reset();
          accounting?.flush();
          stopProgressLoop();
          clearStallTimer();
          reportProgress(event);
        }}
        onended={() => {
          accounting?.reset();
          accounting?.flush();
          stopProgressLoop();
          clearStallTimer();
          onEnded?.();
        }}
      >
        {#if chapterTrackUrl}
          {#key chapterTrackUrl}<track kind="chapters" src={chapterTrackUrl} label="Chapters" default />{/key}
        {/if}
        {#each tracks as track (track.src)}
          <track
            kind={track.kind ?? 'subtitles'}
            src={track.renderer === 'jassub' ? (track.sourceUrl ?? track.src) : track.src}
            srclang={track.srclang}
            label={track.label}
            data-caption-renderer={track.renderer ?? 'native'}
          />
        {/each}
      </svelte:element>
      {#if audioOnly}
        <div class="pointer-events-none absolute inset-0 grid place-items-center bg-neutral text-neutral-content" aria-hidden="true">
          <Music2 class="size-14 opacity-60" />
          {#if poster}
            <img src={poster} alt="" class="absolute inset-0 h-full w-full object-contain"
              onerror={(event) => { if (event.currentTarget instanceof HTMLImageElement) event.currentTarget.hidden = true; }} />
          {/if}
        </div>
      {/if}
      {#if undoTarget}
        <button type="button" class="btn btn-sm btn-neutral absolute right-3 top-3 z-10" onclick={undoSkip}>
          Undo {undoTarget.segment.title} skip
        </button>
      {:else if activeSegment}
        {@const segment = activeSegment}
        <button type="button" class="btn btn-sm btn-neutral absolute right-3 top-3 z-10" onclick={() => skipSegment(segment)}>
          Skip {segment.title}
        </button>
      {/if}
      {@render overlay?.()}
    </video-skin>
  </video-player>
{:else}
  <div class="grid h-full w-full place-items-center">
    <span class="loading loading-spinner loading-md"></span>
  </div>
{/if}

<style>
  :global(video[data-caption-appearance]::cue) {
    font-family: var(--fs-caption-font);
    font-size: var(--fs-caption-size);
    color: var(--fs-caption-color);
    background-color: var(--fs-caption-background);
  }
</style>
