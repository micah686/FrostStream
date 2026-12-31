/** Shared capabilities select deployment behavior; session mode alone does not identify Lite. */
export interface SystemCapabilities {
  deploymentMode: 'Full' | 'Lite';
  integrations: { search: boolean; liveChat: boolean; potProvider: boolean };
  accessManagement: { enabled: boolean };
  backups: {
    provider: string;
    full: boolean;
    differential: boolean;
    incremental: boolean;
    verification: boolean;
    pointInTimeRecovery: boolean;
    deepVerification?: boolean;
  };
}

export function requiresLogin(status: number): boolean {
  return status === 401;
}
