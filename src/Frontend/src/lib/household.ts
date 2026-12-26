import { installApiFetch } from './api/http.js';
export type Member = {
  subject: string; name: string; child: boolean; approved: string[]; minutes: number;
  remaining: number | null; requested: number; watching: string | null; sessions: string[];
};
export type Room = {
  code: string; media: string; host: boolean; playing: boolean; speed: number; position: number;
  people: string[]; chat: {name: string; text: string; sent: number}[]; revision: number;
};
export type Social = {
  self?: Member; language?: string; locked: boolean; pinSet: boolean; sharing: boolean; secret?: string;
  members?: Member[]; room?: Room; error?: string;
  links?: {id:string; owner:string; label:string; expires:number; media:string[]; play:boolean; download:boolean; password:boolean}[];
  inbox?: {id:string; media:string; from:string; message:string; sent:number}[];
};
export async function social(action:string, input:Record<string,unknown>={}, route=''):Promise<Social> {
  installApiFetch();
  const response = await fetch('/api/household'+route, {
    method:'POST', headers:{'Content-Type':'application/json'}, body:JSON.stringify({action,...input})
  });
  const data = await response.json().catch(()=>null);
  if (!response.ok || !data) throw new Error(data?.error ?? (response.status===403?'Access denied.':response.status===429?'Try again in a minute.':'Request failed.'));
  return data;
}
export function mediaId(value:string) {
  return value.trim().split('/').pop()?.split(/[?#]/)[0] ?? '';
}
export function viewingTime(seconds:number|null) {
  return seconds == null ? 'Unlimited' : Math.floor(seconds/60)+'m '+seconds%60+'s';
}
export async function captions(media:string) {
  const response = await fetch('/api/media/watch/'+media+'/captions');
  return response.ok ? await response.json() as {languageCode:string;name:string;url:string;renderer:string}[] : [];
}

const translations:Record<string,[string,string]> = {
  "Continue watching":["Seguir viendo", "Continuer la lecture"],
  "Pick up where you left off across devices":["Continúa en cualquier dispositivo", "Reprenez la lecture sur tous vos appareils"],
  "Videos in your library":["Vídeos en tu biblioteca", "Vidéos dans votre bibliothèque"],
  "Channels followed":["Canales seguidos", "Chaînes suivies"],
  "Ready to watch offline":["Disponible sin conexión", "Disponible hors ligne"],
  "See all":["Ver todo", "Tout voir"],
  "Private viewing":["Modo privado", "Mode privé"],
  "Your playlists, saved videos, and files on this server.":["Tus listas, vídeos y archivos en este servidor.", "Vos listes, vidéos et fichiers sur ce serveur."],
  "Videos":["Vídeos", "Vidéos"],
  "Downloaded":["Descargados", "Téléchargements"],
  "Watched":["Vistos", "Déjà vus"],
  "Your playlists":["Tus listas", "Vos listes"],
  "Downloaded playlists":["Listas descargadas", "Listes téléchargées"],
  "No playlists yet":["Aún no hay listas", "Aucune liste pour le moment"],
  "No downloaded playlists":["Sin listas descargadas", "Aucune liste téléchargée"],
  "Previous":["Anterior", "Précédent"],
  "Next":["Siguiente", "Suivant"],
  "Login":["Iniciar sesión", "Connexion"],
  "Display name":["Nombre visible", "Nom affiché"],
  "Username":["Usuario", "Identifiant"],
  "Your FrostStream account and current session details.":["Tu cuenta de FrostStream y sesión actual.", "Votre compte FrostStream et votre session en cours."],
  "Email":["Correo electrónico", "Adresse e-mail"],
  "Groups":["Grupos", "Groupes"],
  "Session expires":["Caducidad de la sesión", "Expiration de la session"],
  "Sign out":["Cerrar sesión", "Déconnexion"],
  "Minutes":["Minutos", "Minutes"],
  "Unlock":["Desbloquear", "Déverrouiller"],
  "Public links":["Enlaces públicos", "Liens publics"],
  "Viewing now":["Viendo ahora", "En cours de lecture"],
  "Start a room":["Crear sala", "Créer un salon"],
  "Watch video":["Ver vídeo", "Regarder la vidéo"],
  "Dismiss":["Descartar", "Ignorer"],
  "Create link":["Crear enlace", "Créer un lien"],
  "Revoke":["Revocar", "Révoquer"],
  "File download":["Descarga del archivo", "Téléchargement du fichier"],
  "Enable public access":["Activar acceso público", "Activer le partage public"],
  "Disable public access":["Desactivar acceso público", "Désactiver le partage public"],
  "Room chat":["Chat de la sala", "Discussion du salon"],
  "Send":["Enviar", "Envoyer"],
  "Leave":["Salir", "Quitter"],
  "Close room":["Cerrar sala", "Fermer le salon"],
  "Set PIN":["Definir PIN", "Définir le code"],
  "Remove PIN":["Eliminar PIN", "Supprimer le code"],
  "Household settings PIN":["PIN familiar", "Code du foyer"],
  "Save profile":["Guardar perfil", "Enregistrer le profil"],
  "Edit profile":["Editar perfil", "Modifier le profil"],
  "Child profile":["Perfil infantil", "Profil enfant"],
  "No approved videos yet.":["Sin vídeos aprobados.", "Aucune vidéo approuvée."],
  "No recommendations yet.":["Sin recomendaciones.", "Aucune recommandation."],
  "No active links.":["Sin enlaces activos.", "Aucun lien actif."],
  "Recommend selected video":["Recomendar vídeo", "Recommander cette vidéo"],
  "Video URL or media GUID":["URL o identificador del vídeo", "URL ou identifiant de la vidéo"],
  "Share, recommend or watch together":["Compartir, recomendar o ver juntos", "Partager, recommander ou regarder ensemble"],

  Home:['Inicio','Accueil'], Library:['Biblioteca','Bibliothèque'], Channels:['Canales','Chaînes'],
  Playlists:['Listas','Listes de lecture'], 'Personal library':['Biblioteca personal','Bibliothèque personnelle'],
  Inbox:['Bandeja de entrada','Réception'], Shorts:['Cortos','Vidéos courtes'], Recommended:['Recomendados','Recommandations'],
  'Watch Later':['Ver más tarde','À regarder'], Bookmarks:['Marcadores','Signets'], Queue:['Cola','File de lecture'],
  History:['Historial','Historique'], 'Viewing insights':['Estadísticas','Statistiques'], Liked:['Me gusta','Favoris'],
  Download:['Descargar','Télécharger'], Jobs:['Tareas','Tâches'], Creators:['Creadores','Créateurs'],
  Settings:['Ajustes','Paramètres'], Server:['Servidor','Serveur'], You:['Tú','Vous'],
  'Sharing & household':['Compartir y familia','Partage et famille'], 'Interface language':['Idioma de la interfaz','Langue de l’interface'],
  'Watch Together':['Ver juntos','Regarder ensemble'], Recommendations:['Recomendaciones','Recommandations'],
  'My videos':['Mis vídeos','Mes vidéos'], 'Ask for more time':['Pedir más tiempo','Demander du temps'],
  'Search your library, channels, comments...':['Buscar en biblioteca, canales, comentarios…','Rechercher dans la bibliothèque, les chaînes, les commentaires…'],
  Overview:['Resumen','Aperçu'], Notes:['Notas','Notes'], Tags:['Etiquetas','Étiquettes'], Appearance:['Apariencia','Apparence'],
  Notifications:['Notificaciones','Notifications'], Playback:['Reproducción','Lecture'], Storage:['Almacenamiento','Stockage'],
  'Archive rules':['Reglas de archivo','Règles d’archivage'], Metadata:['Metadatos','Métadonnées'], Import:['Importar','Importer'],
  System:['Sistema','Système'], Statistics:['Estadísticas','Statistiques'], Workers:['Procesos','Agents'],
  'Media tools':['Herramientas multimedia','Outils multimédia'], Backups:['Copias de seguridad','Sauvegardes'],
  Schedules:['Horarios','Planifications'], Experience:['Experiencia','Expérience'], Archiving:['Archivo','Archivage'],
  'Config sets':['Configuraciones','Configurations'], 'Option presets':['Preajustes','Préréglages'],
  'Cookie management':['Gestión de cookies','Gestion des cookies'], 'Access control':['Control de acceso','Contrôle d’accès'],
  'User viewing insights':['Actividad de usuarios','Activité des utilisateurs']
};
export function translate(language:string|undefined, key:string) {
  return language==='es' ? translations[key]?.[0] ?? key : language==='fr' ? translations[key]?.[1] ?? key : key;
}
