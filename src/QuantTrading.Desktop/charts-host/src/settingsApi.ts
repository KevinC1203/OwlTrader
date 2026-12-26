export async function downloadApiFile(path: string, fileName: string): Promise<void> {
  const response = await fetch(`${apiBase()}${path}`);
  if (!response.ok) throw new Error(await readError(response));
  const blob = await response.blob();
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  anchor.click();
  URL.revokeObjectURL(url);
}

export async function deleteApi(path: string): Promise<void> {
  const response = await fetch(`${apiBase()}${path}`, { method: 'DELETE' });
  if (!response.ok) throw new Error(await readError(response));
}

export function apiBase(): string {
  const fromWindow = (globalThis as { __OWL_CHART_API__?: string }).__OWL_CHART_API__;
  if (fromWindow) return fromWindow.replace(/\/$/, '');
  const params = new URLSearchParams(globalThis.location.search);
  return (params.get('api') ?? globalThis.location.origin).replace(/\/$/, '');
}

export async function getJson<T>(path: string): Promise<T> {
  const response = await fetch(`${apiBase()}${path}`, { headers: { Accept: 'application/json' } });
  if (!response.ok) throw new Error(await readError(response));
  return (await response.json()) as T;
}

export async function getText(path: string): Promise<string> {
  const response = await fetch(`${apiBase()}${path}`, { headers: { Accept: 'application/json' } });
  if (!response.ok) throw new Error(await readError(response));
  return await response.text();
}

export async function sendJson<T>(path: string, method: string, body?: unknown): Promise<T> {
  const response = await fetch(`${apiBase()}${path}`, {
    method,
    headers: { Accept: 'application/json', 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (!response.ok) throw new Error(await readError(response));
  if (response.status === 204) return undefined as T;
  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

export async function putText(path: string, json: string): Promise<void> {
  const response = await fetch(`${apiBase()}${path}`, {
    method: 'PUT',
    headers: { Accept: 'application/json', 'Content-Type': 'application/json' },
    body: json,
  });
  if (!response.ok) throw new Error(await readError(response));
}

async function readError(response: Response): Promise<string> {
  const text = await response.text();
  try {
    const parsed = JSON.parse(text) as { detail?: string; title?: string };
    return parsed.detail || parsed.title || text || `HTTP ${response.status}`;
  } catch {
    return text || `HTTP ${response.status}`;
  }
}
