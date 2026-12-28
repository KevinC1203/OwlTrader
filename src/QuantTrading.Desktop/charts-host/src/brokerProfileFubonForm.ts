import type { FubonEditorPayload, FubonEditorSaveBody } from './brokerProfileApi';

export type FubonLoginMode = 'password' | 'apiKey';

export type FubonFormDraft = {
  displayName: string;
  loginMode: FubonLoginMode;
  branchNo: string;
  accountNumber: string;
  accountName: string;
  accountType: string;
  userId: string;
  password: string;
  apiKey: string;
  certPath: string;
  certPassword: string;
};

export function normalizeFubonLoginMode(raw: unknown): FubonLoginMode {
  return raw === 'apiKey' ? 'apiKey' : 'password';
}

export function createFubonDraft(payload: FubonEditorPayload): FubonFormDraft {
  const fa = payload.fubonAccount ?? {};
  return {
    displayName: payload.displayName,
    loginMode: normalizeFubonLoginMode(fa.loginMode),
    branchNo: String(fa.branchNo ?? ''),
    accountNumber: String(fa.accountNumber ?? ''),
    accountName: String(fa.accountName ?? ''),
    accountType: String(fa.accountType ?? ''),
    userId: '',
    password: '',
    apiKey: '',
    certPath: String(payload.secrets?.certPath ?? ''),
    certPassword: '',
  };
}

export function buildFubonSaveBody(draft: FubonFormDraft, forTest: boolean): FubonEditorSaveBody {
  const secretsBody: Record<string, string> = {};
  const assign = (key: string, value: string): void => {
    if (value) secretsBody[key] = value;
  };
  assign('userId', draft.userId);
  assign('certPath', draft.certPath);
  assign('certPassword', draft.certPassword);
  if (draft.loginMode === 'password') {
    assign('password', draft.password);
  } else {
    assign('apiKey', draft.apiKey);
  }

  return {
    displayName: draft.displayName || undefined,
    broker: {
      fubonAccount: {
        loginMode: draft.loginMode,
        branchNo: draft.branchNo || null,
        accountNumber: draft.accountNumber || null,
        accountName: draft.accountName || null,
        accountType: draft.accountType || null,
      },
    },
    secrets: Object.keys(secretsBody).length > 0 ? secretsBody : forTest ? {} : undefined,
  };
}