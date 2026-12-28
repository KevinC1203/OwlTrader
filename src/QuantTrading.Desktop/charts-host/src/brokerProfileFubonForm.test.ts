import { describe, expect, it } from 'vitest';
import { buildFubonSaveBody, createFubonDraft } from './brokerProfileFubonForm';

const basePayload = {
  profileId: 'p1',
  displayName: '富邦測試',
  clientId: 'fubon-1',
  connectionRef: 'local-fubon-1',
  fubonAccount: { loginMode: 'password', branchNo: '', accountNumber: '', accountName: '', accountType: 'F' },
  secrets: { hasUserId: false, hasPassword: false, hasApiKey: false, hasCertPassword: false },
};

describe('brokerProfileFubonForm', () => {
  it('buildFubonSaveBody includes draft values (save and test-connection payloads)', () => {
    const draft = createFubonDraft(basePayload);
    draft.userId = 'USER-XYZ';
    draft.password = 'pass-123';
    draft.certPath = '/path/cert.p12';
    draft.certPassword = 'cert-456';
    draft.branchNo = '001';
    draft.accountNumber = '999';

    const saveBody = buildFubonSaveBody(draft, false);
    expect(saveBody.secrets?.userId).toBe('USER-XYZ');
    expect(saveBody.secrets?.password).toBe('pass-123');
    expect(saveBody.secrets?.certPath).toBe('/path/cert.p12');
    expect(saveBody.secrets?.certPassword).toBe('cert-456');
    expect(saveBody.broker?.fubonAccount?.branchNo).toBe('001');
    expect(saveBody.broker?.fubonAccount?.accountNumber).toBe('999');

    const testBody = buildFubonSaveBody(draft, true);
    expect(testBody.secrets?.userId).toBe('USER-XYZ');
    expect(Object.keys(testBody.secrets ?? {}).length).toBeGreaterThan(0);
  });
});