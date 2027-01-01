import { deleteApi, getJson, sendJson } from './settingsApi';

export type BrokerAdapterType = {
  adapterKind: string;
  label: string;
};

export type BrokerProfileStatus = {
  profileId: string;
  displayName: string;
  adapterKind: string;
  clientId: string;
  enabled: boolean;
  connectionState: string;
  lastError?: string | null;
  paperInitialBalance?: string | null;
};

export type FubonAccountFields = {
  loginMode?: string;
  branchNo?: string | null;
  accountNumber?: string | null;
  accountName?: string | null;
  accountType?: string | null;
};

export type FubonSecretsMeta = {
  connectionRef?: string;
  hasUserId?: boolean;
  hasPassword?: boolean;
  certPath?: string | null;
  hasCertPassword?: boolean;
  hasApiKey?: boolean;
};

export type FubonEditorPayload = {
  profileId: string;
  displayName: string;
  clientId: string;
  connectionRef?: string | null;
  fubonAccount: FubonAccountFields;
  secrets: FubonSecretsMeta;
};

export type PaperEditorPayload = {
  profileId: string;
  displayName: string;
  clientId: string;
  paperInitialBalance: string;
};

export type FubonEditorSaveBody = {
  displayName?: string;
  broker: {
    fubonAccount: FubonAccountFields;
  };
  secrets?: {
    userId?: string;
    password?: string;
    apiKey?: string;
    certPath?: string;
    certPassword?: string;
  };
};

export type PaperEditorSaveBody = {
  displayName?: string;
  paperInitialBalance?: string;
};

export type FubonDiscoveredAccount = {
  accountName: string;
  branchNo: string;
  accountNumber: string;
  accountType: string;
  displaySummary: string;
};

export type TestConnectionResponse = {
  ok: boolean;
  accounts?: FubonDiscoveredAccount[];
};

export async function fetchBrokerAdapters(): Promise<BrokerAdapterType[]> {
  const payload = await getJson<{ adapters: BrokerAdapterType[] }>('/api/broker-profiles/adapters');
  return payload.adapters ?? [];
}

export async function fetchBrokerProfiles(): Promise<BrokerProfileStatus[]> {
  const payload = await getJson<{ profiles: BrokerProfileStatus[] }>('/api/broker-profiles');
  return payload.profiles ?? [];
}

export async function createBrokerProfile(adapterKind: string, displayName: string): Promise<BrokerProfileStatus> {
  return sendJson<BrokerProfileStatus>('/api/broker-profiles', 'POST', { adapterKind, displayName });
}

export async function renameBrokerProfile(profileId: string, displayName: string): Promise<BrokerProfileStatus> {
  return sendJson<BrokerProfileStatus>(
    `/api/broker-profiles/${encodeURIComponent(profileId)}/rename`,
    'PUT',
    { displayName },
  );
}

export async function setBrokerProfileEnabled(profileId: string, enabled: boolean): Promise<BrokerProfileStatus> {
  return sendJson<BrokerProfileStatus>(
    `/api/broker-profiles/${encodeURIComponent(profileId)}/enabled`,
    'PUT',
    { enabled },
  );
}

export async function connectBrokerProfile(profileId: string): Promise<BrokerProfileStatus> {
  return sendJson<BrokerProfileStatus>(`/api/broker-profiles/${encodeURIComponent(profileId)}/connect`, 'POST');
}

export async function disconnectBrokerProfile(profileId: string): Promise<BrokerProfileStatus> {
  return sendJson<BrokerProfileStatus>(`/api/broker-profiles/${encodeURIComponent(profileId)}/disconnect`, 'POST');
}

export async function deleteBrokerProfile(profileId: string): Promise<void> {
  await deleteApi(`/api/broker-profiles/${encodeURIComponent(profileId)}`);
}

export async function fetchBrokerEditor(profileId: string): Promise<FubonEditorPayload | PaperEditorPayload> {
  return getJson<FubonEditorPayload | PaperEditorPayload>(
    `/api/broker-profiles/${encodeURIComponent(profileId)}/editor`,
  );
}

export async function saveFubonEditor(profileId: string, body: FubonEditorSaveBody): Promise<FubonEditorPayload> {
  return sendJson<FubonEditorPayload>(
    `/api/broker-profiles/${encodeURIComponent(profileId)}/editor/fubon`,
    'PUT',
    body,
  );
}

export async function savePaperEditor(profileId: string, body: PaperEditorSaveBody): Promise<PaperEditorPayload> {
  return sendJson<PaperEditorPayload>(
    `/api/broker-profiles/${encodeURIComponent(profileId)}/editor/paper`,
    'PUT',
    body,
  );
}

export async function testBrokerProfileConnection(profileId: string): Promise<TestConnectionResponse> {
  return sendJson<TestConnectionResponse>(`/api/broker-profiles/${encodeURIComponent(profileId)}/test-connection`, 'POST');
}