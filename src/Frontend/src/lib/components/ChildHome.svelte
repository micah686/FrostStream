<script lang="ts">
  import { onMount } from 'svelte';
  import { social,translate,viewingTime,captions,type Social } from '#lib/household.js';
  import { theme, themes, themeLabels, setTheme } from '#lib/stores/theme.js';
  import { page } from '$app/state';
  import { switchProfile } from '#lib/authentication.js';
  import { logout } from '#lib/api/http.js';
  import LanguageSelect from './LanguageSelect.svelte';
  let { initial }:{ initial:Social } = $props();
  let current = $state<Social>();
  const profile = $derived((current ?? initial).self!);
  const t = (key:string)=>translate(initial.language,key);
  let player = $state<HTMLVideoElement>();
  let chosen = $state('');
  let ready = $state('');
  let tracks = $state<Awaited<ReturnType<typeof captions>>>([]);
  let notice = $state('');
  let pin = $state('');
  let extra = $state(15);
  async function pulse(media:string, playing:boolean) {
    try {
      const value = await social('pulse',{media,playing});
      if(media===chosen && value.self) current = {...(current ?? initial),self:value.self};
      return true;
    } catch(e) {
      if(media===chosen) {
        chosen='';
        player?.pause();
        notice=(e as Error).message;
      }
      return false;
    }
  }
  async function play(id:string) {
    notice='';
    chosen=id;
    tracks=[];
    if (!await pulse(id,true) || chosen!==id) return;
    ready=id;
    const files=await captions(id).catch(()=>[]);
    if (chosen===id) tracks=files;
  }
  async function request(action:string) {
    try {
      if(action==='unlock') await social('unlock',{text:pin},'/unlock');
      else await social('request',{minutes:extra});
      pin='';
      notice=action==='unlock'?'Settings unlocked for five minutes.':'Request sent.';
      await refresh();
    } catch(e) { notice=(e as Error).message; }
  }
  async function refresh(){
    const response=await fetch('/api/household/me',{cache:'no-store'});
    if(response.ok) {
      current=await response.json();
      if(!current?.self?.child) location.reload();
      if(chosen && !current?.self?.approved.includes(chosen)) chosen='';
    }
  }
  onMount(()=>{
    const timer=setInterval(()=>{
      if(chosen && player && !player.paused) void pulse(chosen,true);
      if(!player || player.paused || initial.pinSet) void refresh().catch(()=>{});
    },6000);
    return ()=>clearInterval(timer);
  });
</script>
<main class="mx-auto max-w-4xl space-y-6 p-6">
  <header class="flex items-center justify-between gap-3">
    <h1 class="text-2xl font-bold">{t('My videos')}</h1>
    <span class="badge badge-lg">{viewingTime(profile.remaining)} today</span>
    {#if page.data.canSwitch}<button class="btn" onclick={() => switchProfile(page.data.loginMode)}>Switch profile</button>{/if}
    {#if page.data.canLogout}<button class="btn" onclick={()=>logout()}>{t('Sign out')}</button>{/if}
  </header>
  <p role="status">{notice}</p>
  {#if chosen && ready===chosen}
    <!-- svelte-ignore a11y_media_has_caption (available caption tracks are rendered dynamically) -->
    <video class="max-h-[60vh] w-full rounded-xl bg-black" controls autoplay playsinline bind:this={player}
      src={'/api/media/watch/'+chosen} onplay={()=>pulse(chosen,true)} onpause={()=>chosen && pulse(chosen,false)}>
      {#each tracks as track}
        <track kind="captions" src={track.url} srclang={track.languageCode} label={track.name || track.languageCode}/>
      {/each}
    </video>
  {/if}
  <div class="grid grid-cols-2 gap-4 sm:grid-cols-3">
    {#each profile.approved as id,i}
      <button class="overflow-hidden rounded-xl border border-base-300 pb-3 text-lg" onclick={()=>play(id)}>
        <img class="mb-2 aspect-video w-full bg-base-200 object-cover" src={'/api/media/watch/'+id+'/thumbnail'} alt=""/>
        ▶ {i+1}
      </button>
    {:else}<p>{t('No approved videos yet.')}</p>{/each}
  </div>
  {#if profile.minutes}
    <div class="flex flex-wrap gap-2">
      <label>Minutes <input class="input w-24" type="number" min="1" max="120" bind:value={extra}/></label>
      <button class="btn" onclick={()=>request('request')}>{t('Ask for more time')}</button>
      {#if profile.requested}<p>{profile.requested} minutes requested</p>{/if}
    </div>
  {/if}
  <details class="space-y-3">
    <summary>{t('Settings')}</summary>
    {#if (current ?? initial).locked}
      <label>PIN <input class="input w-40" type="password" inputmode="numeric" bind:value={pin}/></label>
      <button class="btn" onclick={()=>request('unlock')}>{t('Unlock')}</button>
    {:else}
      <LanguageSelect language={initial.language}/>
      <label>{t('Appearance')}
        <select class="select" value={$theme} onchange={e=>{const value=themes.find(x=>x===e.currentTarget.value);if(value)setTheme(value);}}>
          {#each themes as value}<option value={value}>{themeLabels[value]}</option>{/each}
        </select>
      </label>
    {/if}
  </details>
</main>
