<script lang="ts">
  import { social,translate } from '#lib/household.js';
  let { language }: { language?: string } = $props();
  let problem = $state('');
  async function change(value:string) {
    try {
      await social('language',{text:value},'/language');
      location.reload();
    } catch(e) { problem = (e as Error).message; }
  }
</script>
<label>{translate(language,'Interface language')}
  <select class="select w-auto" value={language ?? 'en'} onchange={e=>change(e.currentTarget.value)}>
    <option value="en">English</option><option value="es">Español</option><option value="fr">Français</option>
  </select>
</label>
{#if problem}<p role="alert">{problem}</p>{/if}
