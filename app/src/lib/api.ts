import type {
  BatchResizeRequest,
  HealthInfo,
  InspectedImage,
  JobSnapshot,
  PreviewRequest,
  PreviewResponse,
  ResizePreset,
  SidecarSettings,
  UndoResult,
} from '../types';

export class SidecarApiError extends Error {
  readonly status: number;

  constructor(message: string, status: number) {
    super(message);
    this.name = 'SidecarApiError';
    this.status = status;
  }
}

export class SidecarClient {
  readonly baseUrl: string;
  private readonly token: string;

  constructor(port: number, token: string) {
    this.baseUrl = `http://127.0.0.1:${port}/api`;
    this.token = token;
  }

  private headers(contentType?: string): HeadersInit {
    const h: Record<string, string> = {
      Authorization: `Bearer ${this.token}`,
    };
    if (contentType) h['Content-Type'] = contentType;
    return h;
  }

  private async requestJson<T>(path: string, init: RequestInit = {}): Promise<T> {
    const res = await fetch(`${this.baseUrl}${path}`, {
      ...init,
      headers: {
        ...this.headers(init.body ? 'application/json' : undefined),
        ...(init.headers as Record<string, string> | undefined),
      },
    });
    if (!res.ok) {
      let detail = `Request failed (${res.status})`;
      try {
        const body = (await res.json()) as { title?: string; detail?: string };
        detail = body.title ?? body.detail ?? detail;
      } catch {
        // ignore non-json error body
      }
      throw new SidecarApiError(detail, res.status);
    }
    if (res.status === 204) return undefined as T;
    return (await res.json()) as T;
  }

  getHealth(): Promise<HealthInfo> {
    return this.requestJson<HealthInfo>('/health');
  }

  inspectFiles(paths: string[], includeSubfolders = true): Promise<InspectedImage[]> {
    return this.requestJson<InspectedImage[]>('/files/inspect', {
      method: 'POST',
      body: JSON.stringify({ paths, includeSubfolders }),
    });
  }

  pasteClipboardImage(base64Data: string, fileName?: string): Promise<InspectedImage> {
    return this.requestJson<InspectedImage>('/files/clipboard', {
      method: 'POST',
      body: JSON.stringify({ base64Data, fileName }),
    });
  }

  async fetchThumbnailBlobUrl(path: string, size = 240, signal?: AbortSignal): Promise<string> {
    const res = await fetch(`${this.baseUrl}/files/thumbnail`, {
      method: 'POST',
      headers: this.headers('application/json'),
      body: JSON.stringify({ path, size }),
      signal,
    });
    if (!res.ok) throw new SidecarApiError(`Thumbnail failed (${res.status})`, res.status);
    const blob = await res.blob();
    return URL.createObjectURL(blob);
  }

  async fetchOriginalDisplayBlobUrl(path: string, size = 1400, signal?: AbortSignal): Promise<string> {
    const res = await fetch(`${this.baseUrl}/files/original`, {
      method: 'POST',
      headers: this.headers('application/json'),
      body: JSON.stringify({ path, size }),
      signal,
    });
    if (!res.ok) throw new SidecarApiError(`Original fetch failed (${res.status})`, res.status);
    const blob = await res.blob();
    return URL.createObjectURL(blob);
  }

  renderPreview(req: PreviewRequest, signal?: AbortSignal): Promise<PreviewResponse> {
    return this.requestJson<PreviewResponse>('/preview', {
      method: 'POST',
      body: JSON.stringify(req),
      signal,
    });
  }

  startJob(req: BatchResizeRequest): Promise<JobSnapshot> {
    return this.requestJson<JobSnapshot>('/jobs', {
      method: 'POST',
      body: JSON.stringify(req),
    });
  }

  getJob(jobId: string): Promise<JobSnapshot> {
    return this.requestJson<JobSnapshot>(`/jobs/${encodeURIComponent(jobId)}`);
  }

  pauseJob(jobId: string): Promise<JobSnapshot> {
    return this.requestJson<JobSnapshot>(`/jobs/${encodeURIComponent(jobId)}/pause`, {
      method: 'POST',
    });
  }

  resumeJob(jobId: string): Promise<JobSnapshot> {
    return this.requestJson<JobSnapshot>(`/jobs/${encodeURIComponent(jobId)}/resume`, {
      method: 'POST',
    });
  }

  async cancelJob(jobId: string): Promise<void> {
    const res = await fetch(`${this.baseUrl}/jobs/${encodeURIComponent(jobId)}/cancel`, {
      method: 'POST',
      headers: this.headers(),
    });
    if (!res.ok && res.status !== 409) {
      throw new SidecarApiError(`Cancel failed (${res.status})`, res.status);
    }
  }

  undoJob(jobId: string): Promise<UndoResult> {
    return this.requestJson<UndoResult>(`/jobs/${encodeURIComponent(jobId)}/undo`, {
      method: 'POST',
    });
  }

  /**
   * Streams Server-Sent Events over authenticated fetch (never leaks token in URL).
   */
  async subscribeJobEvents(
    jobId: string,
    onSnapshot: (snapshot: JobSnapshot) => void,
    signal: AbortSignal,
  ): Promise<void> {
    const res = await fetch(`${this.baseUrl}/jobs/${encodeURIComponent(jobId)}/events`, {
      method: 'GET',
      headers: {
        ...this.headers(),
        Accept: 'text/event-stream',
      },
      signal,
    });

    if (!res.ok || !res.body) {
      throw new SidecarApiError(`Job stream failed (${res.status})`, res.status);
    }

    const reader = res.body.getReader();
    const decoder = new TextDecoder();
    let buffer = '';

    while (true) {
      const { value, done } = await reader.read();
      if (done) break;
      buffer += decoder.decode(value, { stream: true });

      let sepIndex = buffer.indexOf('\n\n');
      while (sepIndex >= 0) {
        const rawBlock = buffer.slice(0, sepIndex);
        buffer = buffer.slice(sepIndex + 2);
        const dataLines = rawBlock
          .split(/\r?\n/)
          .filter((l) => l.startsWith('data:'))
          .map((l) => l.slice(5).trim());
        if (dataLines.length > 0) {
          try {
            const parsed = JSON.parse(dataLines.join('\n')) as JobSnapshot;
            onSnapshot(parsed);
          } catch {
            // ignore malformed event chunk
          }
        }
        sepIndex = buffer.indexOf('\n\n');
      }
    }
  }

  getPresets(): Promise<ResizePreset[]> {
    return this.requestJson<ResizePreset[]>('/presets');
  }

  savePreset(preset: ResizePreset): Promise<ResizePreset> {
    return this.requestJson<ResizePreset>(`/presets/${encodeURIComponent(preset.id)}`, {
      method: 'PUT',
      body: JSON.stringify(preset),
    });
  }

  deletePreset(id: string): Promise<void> {
    return this.requestJson<void>(`/presets/${encodeURIComponent(id)}`, {
      method: 'DELETE',
    });
  }

  getSettings(): Promise<SidecarSettings> {
    return this.requestJson<SidecarSettings>('/settings');
  }

  saveSettings(settings: SidecarSettings): Promise<SidecarSettings> {
    return this.requestJson<SidecarSettings>('/settings', {
      method: 'PUT',
      body: JSON.stringify(settings),
    });
  }
}
