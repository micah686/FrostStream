<script lang="ts">
  import SettingsLayout from '#lib/components/settings/SettingsLayout.svelte';
  let { data, children } = $props();
</script>
<SettingsLayout {data} {children} />
