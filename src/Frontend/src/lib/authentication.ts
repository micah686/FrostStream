import { logout, sendJson } from '#lib/api/http.js';

export type LoginMode = 'None' | 'Shared' | 'Profile' | 'Oidc' | 'Proxy';

export function switchProfile(mode: LoginMode | undefined) {
  if (mode === 'Profile') return logout();
  window.location.assign('/signin');
}

export interface LoginPrompt {
  mode: LoginMode;
  picker: boolean;
  username: boolean;
  password: boolean;
  passkey: boolean;
  profiles: string[];
  undo: boolean;
  authenticated: boolean;
}

export interface LoginSettings {
  revision: string;
  mode: LoginMode;
  username: string;
  hasPassword: boolean;
  passkeys: string[];
  profiles: {
    subject: string | null;
    name: string;
    password?: string;
    hasPassword: boolean;
    oidcIdentity: string;
    proxyIdentity: string;
  }[];
  oidc: {
    bundled: boolean;
    issuer: string;
    clientId: string;
    origin: string;
    scopes: string;
    claim: string;
    gateway: boolean;
    logoutUrl: string;
  };
  bundled: { issuer: string; origin: string; clientId: string } | null;
  hasClientSecret: boolean;
  proxy: { header: string; address: string; logoutUrl: string };
  peer: string;
  hasProxyKey: boolean;
}

export async function passkey(enroll: boolean): Promise<string> {
  if (location.hostname.startsWith('[') || /^\d+(\.\d+){3}$/.test(location.hostname)) {
    throw new Error('Passkeys need a domain name. Open FrostStream using localhost or an HTTPS hostname.');
  }
  if (!window.isSecureContext || !window.PublicKeyCredential?.parseCreationOptionsFromJSON ||
      !window.PublicKeyCredential?.parseRequestOptionsFromJSON) {
    throw new Error('Use a browser with passkey support on HTTPS or localhost.');
  }
  const options = await sendJson<PublicKeyCredentialCreationOptionsJSON & PublicKeyCredentialRequestOptionsJSON>(
    enroll ? '/api/auth/settings/passkey' : '/api/auth/signin/passkey', 'POST', {});
  const credential = enroll
    ? await navigator.credentials.create({ publicKey: PublicKeyCredential.parseCreationOptionsFromJSON(options) })
    : await navigator.credentials.get({ publicKey: PublicKeyCredential.parseRequestOptionsFromJSON(options) });
  if (!(credential instanceof PublicKeyCredential)) throw new Error('Passkey request cancelled.');
  return JSON.stringify(credential.toJSON());
}
