/**
 * Unified REST API Client for MiniCopilotHub
 */

async function request(url, options = {}) {
  const { body, headers = {}, ...rest } = options;
  const init = {
    credentials: 'include',
    headers: {
      ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}),
      ...headers
    },
    ...(body !== undefined ? { body: typeof body === 'string' ? body : JSON.stringify(body) } : {}),
    ...rest
  };

  const res = await fetch(url, init);
  if (!res.ok) {
    let message = res.status === 403 ? 'Tài khoản của bạn chưa được xem hoặc sửa phần này.' : res.status === 401 ? 'Vui lòng đăng nhập để tiếp tục.' : `Yêu cầu thất bại (HTTP ${res.status})`;
    try {
      const errData = await res.json();
      message = errData?.message || errData?.error || errData?.title || message;
    } catch {
      const txt = await res.text().catch(() => '');
      if (txt) message = txt.slice(0, 220);
    }
    const error = new Error(message);
    error.status = res.status;
    throw error;
  }

  if (res.status === 204) return null;
  const ct = res.headers.get('content-type') || '';
  if (ct.includes('application/json')) {
    return res.json();
  }
  return res.text();
}

export function toList(payload) {
  if (Array.isArray(payload)) return payload;
  if (Array.isArray(payload?.items)) return payload.items;
  if (Array.isArray(payload?.data)) return payload.data;
  if (Array.isArray(payload?.rows)) return payload.rows;
  if (Array.isArray(payload?.endpoints)) return payload.endpoints;
  if (Array.isArray(payload?.apps)) return payload.apps;
  if (Array.isArray(payload?.policies)) return payload.policies;
  if (Array.isArray(payload?.accounts)) return payload.accounts;
  if (Array.isArray(payload?.keys)) return payload.keys;
  if (Array.isArray(payload?.events)) return payload.events;
  if (Array.isArray(payload?.alerts)) return payload.alerts;
  if (Array.isArray(payload?.history)) return payload.history;
  return [];
}

function buildQuery(params = {}) {
  const sp = new URLSearchParams();
  Object.entries(params).forEach(([k, v]) => {
    if (v !== undefined && v !== null && String(v).trim() !== '') {
      sp.set(k, String(v));
    }
  });
  const q = sp.toString();
  return q ? `?${q}` : '';
}

export const api = {
  // Auth / Session
  getSession: () => request('/api/auth/session'),
  logout: () => request('/api/auth/logout', { method: 'POST' }),

  // 1. Dashboard
  getDashboardSummary: () => request('/api/v1/dashboard/summary'),

  // 2. API Registry & Function Citations
  getRegistryApps: () => request('/api/v1/registry/apps'),
  getRegistryEndpoints: (params = {}) => request(`/api/v1/registry/endpoints${buildQuery(params)}`),
  syncRegistryApp: (appCode) => request(`/api/v1/registry/sync/${encodeURIComponent(appCode)}`, { method: 'POST' }),
  createEndpoint: (payload) => request('/api/v1/registry/endpoints', { method: 'POST', body: payload }),
  updateEndpoint: (id, payload) => request(`/api/v1/registry/endpoints/${encodeURIComponent(id)}`, { method: 'PUT', body: payload }),
  deleteEndpoint: (id) => request(`/api/v1/registry/endpoints/${encodeURIComponent(id)}`, { method: 'DELETE' }),

  // 3. RBAC Policies, Accounts & Simulator
  getRbacPolicies: (params = {}) => request(`/api/v1/rbac/policies${buildQuery(params)}`),
  createRbacPolicy: (payload) => request('/api/v1/rbac/policies', { method: 'POST', body: payload }),
  updateRbacPolicy: (id, payload) => request(`/api/v1/rbac/policies/${encodeURIComponent(id)}`, { method: 'PUT', body: payload }),
  deleteRbacPolicy: (id) => request(`/api/v1/rbac/policies/${encodeURIComponent(id)}`, { method: 'DELETE' }),
  getRbacAccounts: (params = {}) => request(`/api/v1/rbac/accounts${buildQuery(params)}`),
  assignAccountRole: (email, payload) =>
    request(`/api/v1/rbac/accounts/${encodeURIComponent(email)}/assign-role`, { method: 'POST', body: payload }),
  evaluateAccess: (payload) => request('/api/v1/rbac/evaluate', { method: 'POST', body: payload }),
  getRbacHistory: (params = {}) => request(`/api/v1/rbac/history${buildQuery(params)}`),

  // 4. Vault Keys & Service Tokens
  getVaultKeys: (params = {}) => request(`/api/v1/vault/keys${buildQuery(params)}`),
  createVaultKey: (payload) => request('/api/v1/vault/keys', { method: 'POST', body: payload }),
  updateVaultKey: (id, payload) => request(`/api/v1/vault/keys/${encodeURIComponent(id)}`, { method: 'PUT', body: payload }),
  deleteVaultKey: (id) => request(`/api/v1/vault/keys/${encodeURIComponent(id)}`, { method: 'DELETE' }),
  toggleVaultKey: (id) => request(`/api/v1/vault/keys/${encodeURIComponent(id)}/toggle`, { method: 'POST' }),
  testVaultKey: (id) => request(`/api/v1/vault/keys/${encodeURIComponent(id)}/test`, { method: 'POST' }),

  // 5. Behavior Monitor & Anomaly Alerts
  getMonitorEvents: (params = {}) => request(`/api/v1/monitor/events${buildQuery(params)}`),
  getMonitorAlerts: (params = {}) => request(`/api/v1/monitor/alerts${buildQuery(params)}`),
  resolveAlert: (id, payload = {}) =>
    request(`/api/v1/monitor/alerts/${encodeURIComponent(id)}/resolve`, { method: 'POST', body: payload }),
  suspendUser: (email, payload = {}) =>
    request(`/api/v1/monitor/users/${encodeURIComponent(email)}/suspend`, { method: 'POST', body: payload }),
  unsuspendUser: (email) =>
    request(`/api/v1/monitor/users/${encodeURIComponent(email)}/unsuspend`, { method: 'POST' }),
  fetchMonitorPdfBlob: async (params = {}) => {
    const res = await fetch(`/api/v1/monitor/export/pdf${buildQuery(params)}`, { credentials: 'include' });
    if (!res.ok) throw new Error(`Không thể tạo báo cáo PDF (HTTP ${res.status})`);
    return res.blob();
  },
  downloadMonitorXlsx: async (params = {}) => {
    const res = await fetch(`/api/v1/monitor/export/xlsx${buildQuery(params)}`, { credentials: 'include' });
    if (!res.ok) throw new Error(`Không thể xuất file Excel (HTTP ${res.status})`);
    const blob = await res.blob();
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `MiniCopilotHub-GiamSatHanhVi-${new Date().toISOString().slice(0, 10)}.xlsx`;
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 5000);
  },

  // 6. Copilot Console
  copilotChat: (payload) => request('/api/v1/copilot/chat', { method: 'POST', body: payload }),
  copilotConfirm: (actionId) => request(`/api/v1/copilot/confirm/${encodeURIComponent(actionId)}`, { method: 'POST' }),
  copilotCancel: (actionId) => request(`/api/v1/copilot/cancel/${encodeURIComponent(actionId)}`, { method: 'POST' }),
  copilotApis: () => request('/api/v1/copilot/apis'),
  copilotMeta: () => request('/api/v1/copilot/meta'),

  // 7. Expiring Shareable MCP Access Tokens
  getMcpTokens: () => request('/api/v1/mcp-tokens'),
  createMcpToken: (payload) => request('/api/v1/mcp-tokens', { method: 'POST', body: payload }),
  getMcpShareBundle: (id) => request(`/api/v1/mcp-tokens/${encodeURIComponent(id)}/share-bundle`),
  extendMcpToken: (id, payload) => request(`/api/v1/mcp-tokens/${encodeURIComponent(id)}/extend`, { method: 'POST', body: payload }),
  revokeMcpToken: (id, payload = {}) => request(`/api/v1/mcp-tokens/${encodeURIComponent(id)}/revoke`, { method: 'POST', body: payload }),
  deleteMcpToken: (id) => request(`/api/v1/mcp-tokens/${encodeURIComponent(id)}`, { method: 'DELETE' }),

  // 8. Public MCP Server (Authenticated strictly via expiring MCP Token)
  getMcpInfo: async (token) => {
    const res = await fetch(`/api/v1/mcp/info?token=${encodeURIComponent(token || '')}`, {
      headers: token ? { Authorization: `Bearer ${token}` } : {}
    });
    const data = await res.json().catch(() => ({}));
    return { ok: res.ok, status: res.status, data };
  },
  callMcpRpc: async (token, method, params = {}, id = Date.now()) => {
    const res = await fetch(`/mcp?token=${encodeURIComponent(token || '')}`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        ...(token ? { Authorization: `Bearer ${token}` } : {})
      },
      body: JSON.stringify({ jsonrpc: '2.0', id, method, params })
    });
    const data = await res.json().catch(() => ({}));
    return { ok: res.ok, status: res.status, data };
  }
};
