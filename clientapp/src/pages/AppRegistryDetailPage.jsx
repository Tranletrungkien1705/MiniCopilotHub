import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { api, toList } from '../api/client.js';
import {
  ActivityRadarIcon,
  ApiBookIcon,
  PlusIcon,
  SearchIcon,
  ShieldUsersIcon,
  SyncIcon
} from '../components/Icons.jsx';
import { OutcomeBadge, RiskBadge, RiskScoreBar, formatDateTime, prettyJson } from '../components/DetailDrawer.jsx';

const NEW_ENDPOINT = (appCode) => ({
  id: null,
  appCode,
  httpMethod: 'GET',
  routeTemplate: '/api/v1/',
  controllerAction: '',
  displayName: '',
  functionCitation: '',
  sourceReference: '',
  parametersSchemaJson: '{\n  "type": "object",\n  "properties": {}\n}',
  samplePayloadJson: '{}',
  requiredRoles: 'Admin,Manager',
  riskLevel: 'Low',
  requiresConfirmation: false,
  enabled: true
});

function validateJson(str) {
  if (!str || !String(str).trim()) return { ok: true, msg: 'Rỗng (mặc định {})' };
  try {
    JSON.parse(str);
    return { ok: true, msg: 'JSON hợp lệ' };
  } catch (e) {
    return { ok: false, msg: `JSON lỗi: ${e.message}` };
  }
}

export function AppRegistryDetailPage({ appCode, initialEndpointId, onNavigatePath, onToast }) {
  const [tab, setTab] = useState('citations');
  const [appInfo, setAppInfo] = useState(null);
  const [endpoints, setEndpoints] = useState([]);
  const [policies, setPolicies] = useState([]);
  const [events, setEvents] = useState([]);
  const [loading, setLoading] = useState(true);
  const [syncing, setSyncing] = useState(false);
  const [saving, setSaving] = useState(false);

  // Endpoint list filters & selected item
  const [epSearch, setEpSearch] = useState('');
  const [methodFilter, setMethodFilter] = useState('');
  const [selectedId, setSelectedId] = useState(initialEndpointId || null);
  const selectedIdRef = useRef(selectedId);
  const [draft, setDraft] = useState(null);

  useEffect(() => {
    selectedIdRef.current = selectedId;
  }, [selectedId]);

  useEffect(() => {
    if (initialEndpointId) {
      selectedIdRef.current = initialEndpointId;
      setSelectedId(initialEndpointId);
    }
  }, [initialEndpointId]);

  // Inline create RBAC policy form
  const [newPolicy, setNewPolicy] = useState({
    roleName: 'Manager',
    routePattern: '/api/v1/*',
    httpMethods: 'GET,POST',
    effect: 'Allow',
    requireConfirmation: false,
    description: ''
  });

  const loadAll = useCallback(async (preferredId) => {
    setLoading(true);
    try {
      const [appsRes, epRes, polRes, evRes] = await Promise.all([
        api.getRegistryApps(),
        api.getRegistryEndpoints({ appCode }),
        api.getRbacPolicies({ appCode }).catch(() => []),
        api.getMonitorEvents({ appCode }).catch(() => [])
      ]);
      const apps = toList(appsRes);
      const foundApp = apps.find((a) => String(a.appCode).toLowerCase() === String(appCode).toLowerCase()) || {
        appCode,
        appName: appCode,
        category: 'VinaCore App'
      };
      const epList = toList(epRes).filter(
        (e) => String(e.appCode || '').toLowerCase() === String(appCode).toLowerCase()
      );
      const matchesAppScope = (scope) => {
        const raw = String(scope || '*').trim();
        if (!raw || raw === '*') return true;
        const target = String(appCode || '').toLowerCase();
        return raw.split(',').some((s) => {
          const item = s.trim().toLowerCase();
          return item === '*' || item === target;
        });
      };
      setAppInfo(foundApp);
      setEndpoints(epList);
      setPolicies(toList(polRes).filter((p) => matchesAppScope(p.appScope)));
      setEvents(toList(evRes).filter((ev) => !ev.appCode || String(ev.appCode).toLowerCase() === String(appCode).toLowerCase()));

      if (epList.length > 0) {
        const desiredId = preferredId !== undefined
          ? preferredId
          : (selectedIdRef.current || initialEndpointId);
        const preferred = (desiredId && epList.find((e) => String(e.id) === String(desiredId)))
          || epList[0];
        if (preferred) {
          selectedIdRef.current = preferred.id;
          setSelectedId(preferred.id);
          setDraft({
            id: preferred.id,
            appCode: preferred.appCode || appCode,
            httpMethod: preferred.httpMethod || 'GET',
            routeTemplate: preferred.routeTemplate || '',
            controllerAction: preferred.controllerAction || '',
            displayName: preferred.displayName || '',
            functionCitation: preferred.functionCitation || '',
            sourceReference: preferred.sourceReference || '',
            parametersSchemaJson: preferred.parametersSchemaJson || '{}',
            samplePayloadJson: preferred.samplePayloadJson || '{}',
            requiredRoles: preferred.requiredRoles || '',
            riskLevel: preferred.riskLevel || 'Low',
            requiresConfirmation: Boolean(preferred.requiresConfirmation),
            enabled: preferred.enabled !== false,
            updatedAtUtc: preferred.updatedAtUtc
          });
        }
      } else {
        selectedIdRef.current = '__new__';
        setSelectedId('__new__');
        setDraft(NEW_ENDPOINT(appCode));
      }
    } catch (err) {
      onToast?.(err.message || `Không tải được dữ liệu ứng dụng ${appCode}.`, 'error');
    } finally {
      setLoading(false);
    }
  }, [appCode, initialEndpointId, onToast]);

  useEffect(() => {
    loadAll();
  }, [loadAll]);

  const selectEndpoint = (ep) => {
    selectedIdRef.current = ep.id;
    setSelectedId(ep.id);
    setDraft({
      id: ep.id,
      appCode: ep.appCode || appCode,
      httpMethod: ep.httpMethod || 'GET',
      routeTemplate: ep.routeTemplate || '',
      controllerAction: ep.controllerAction || '',
      displayName: ep.displayName || '',
      functionCitation: ep.functionCitation || '',
      sourceReference: ep.sourceReference || '',
      parametersSchemaJson: ep.parametersSchemaJson || '{}',
      samplePayloadJson: ep.samplePayloadJson || '{}',
      requiredRoles: ep.requiredRoles || '',
      riskLevel: ep.riskLevel || 'Low',
      requiresConfirmation: Boolean(ep.requiresConfirmation),
      enabled: ep.enabled !== false,
      updatedAtUtc: ep.updatedAtUtc
    });
  };

  const startCreateNew = () => {
    selectedIdRef.current = '__new__';
    setSelectedId('__new__');
    setDraft(NEW_ENDPOINT(appCode));
    setTab('citations');
  };

  const handleSync = async () => {
    setSyncing(true);
    try {
      const res = await api.syncRegistryApp(appCode);
      onToast?.(
        res?.message || `Đã đồng bộ ${appCode}: phát hiện ${res?.discoveredCount ?? 0} API (+${res?.addedCount ?? 0} mới).`,
        'success'
      );
      await loadAll();
    } catch (err) {
      onToast?.(err.message || `Đồng bộ ${appCode} thất bại.`, 'error');
    } finally {
      setSyncing(false);
    }
  };

  const handleSaveEndpoint = async (e) => {
    e?.preventDefault?.();
    if (!draft || saving) return;
    if (!draft.routeTemplate.trim() || !draft.functionCitation.trim()) {
      onToast?.('Cần nhập Đường dẫn API và Trích dẫn tác dụng hàm.', 'error');
      return;
    }
    const pCheck = validateJson(draft.parametersSchemaJson);
    const sCheck = validateJson(draft.samplePayloadJson);
    if (!pCheck.ok || !sCheck.ok) {
      onToast?.(!pCheck.ok ? pCheck.msg : sCheck.msg, 'error');
      return;
    }

    setSaving(true);
    try {
      const payload = {
        appCode,
        httpMethod: draft.httpMethod,
        routeTemplate: draft.routeTemplate.trim(),
        controllerAction: draft.controllerAction,
        displayName: draft.displayName.trim() || `${draft.httpMethod} ${draft.routeTemplate.trim()}`,
        functionCitation: draft.functionCitation.trim(),
        sourceReference: draft.sourceReference,
        parametersSchemaJson: draft.parametersSchemaJson || '{}',
        samplePayloadJson: draft.samplePayloadJson || '{}',
        requiredRoles: draft.requiredRoles,
        riskLevel: draft.riskLevel,
        requiresConfirmation: Boolean(draft.requiresConfirmation),
        enabled: draft.enabled !== false
      };
      let nextSelectedId = draft.id;
      if (draft.id) {
        await api.updateEndpoint(draft.id, payload);
        onToast?.('Đã lưu trích dẫn hàm & JSON Schema.', 'success');
      } else {
        const created = await api.createEndpoint(payload);
        nextSelectedId = created?.id ?? null;
        if (nextSelectedId) {
          selectedIdRef.current = nextSelectedId;
          setSelectedId(nextSelectedId);
        }
        onToast?.('Đã tạo API & trích dẫn hàm mới.', 'success');
      }
      await loadAll(nextSelectedId);
    } catch (err) {
      onToast?.(err.message || 'Không thể lưu cấu hình API.', 'error');
    } finally {
      setSaving(false);
    }
  };

  const handleDeleteEndpoint = async () => {
    if (!draft?.id || saving) return;
    if (!window.confirm(`Xóa API "${draft.httpMethod} ${draft.routeTemplate}" khỏi kho trích dẫn?`)) return;
    setSaving(true);
    try {
      await api.deleteEndpoint(draft.id);
      onToast?.('Đã xóa API khỏi kho trích dẫn.', 'success');
      selectedIdRef.current = null;
      setSelectedId(null);
      await loadAll(null);
    } catch (err) {
      onToast?.(err.message || 'Không thể xóa API.', 'error');
    } finally {
      setSaving(false);
    }
  };

  const handleCreatePolicy = async (e) => {
    e.preventDefault();
    const roleKey = String(newPolicy.roleName || '').trim();
    const pattern = String(newPolicy.routePattern || '/api/v1/*').trim() || '/api/v1/*';
    const isDeny = String(newPolicy.effect || 'Allow').toLowerCase() === 'deny';
    if (!roleKey) {
      onToast?.('Vui lòng nhập vai trò (Role).', 'error');
      return;
    }
    try {
      await api.createRbacPolicy({
        subjectType: 'Role',
        subjectKey: roleKey,
        displayName: String(newPolicy.description || '').trim() || `${roleKey} — ${isDeny ? 'Chặn' : 'Cho phép'} ${appCode} (${pattern})`,
        appScope: appCode,
        allowedMethods: String(newPolicy.httpMethods || 'GET,POST').trim() || 'GET',
        allowedApiPatterns: isDeny ? '' : pattern,
        deniedApiPatterns: isDeny ? pattern : '',
        dailyQuota: 200,
        requireConfirmForWrites: Boolean(newPolicy.requireConfirmation),
        isSuspended: false,
        suspendReason: ''
      });
      onToast?.(`Đã thêm chính sách RBAC cho ${appCode}.`, 'success');
      setNewPolicy({ roleName: 'Manager', routePattern: '/api/v1/*', httpMethods: 'GET,POST', effect: 'Allow', requireConfirmation: false, description: '' });
      await loadAll();
    } catch (err) {
      onToast?.(err.message || 'Không thể tạo chính sách RBAC.', 'error');
    }
  };

  const handleDeletePolicy = async (pol) => {
    const label = pol.displayName || `${pol.subjectKey || 'Role'} — ${pol.allowedApiPatterns || pol.deniedApiPatterns || '*'}`;
    if (!window.confirm(`Xóa chính sách RBAC "${label}"?`)) return;
    try {
      await api.deleteRbacPolicy(pol.id);
      onToast?.('Đã xóa chính sách RBAC.', 'success');
      await loadAll();
    } catch (err) {
      onToast?.(err.message || 'Không thể xóa chính sách RBAC.', 'error');
    }
  };

  const filteredEndpoints = useMemo(() => {
    const q = epSearch.trim().toLowerCase();
    return endpoints.filter((ep) => {
      if (methodFilter && String(ep.httpMethod).toUpperCase() !== methodFilter) return false;
      if (q && !`${ep.routeTemplate} ${ep.displayName} ${ep.functionCitation} ${ep.requiredRoles}`.toLowerCase().includes(q)) return false;
      return true;
    });
  }, [endpoints, epSearch, methodFilter]);

  const highRiskCount = endpoints.filter((e) => ['high', 'critical'].includes(String(e.riskLevel).toLowerCase())).length;
  const paramValid = draft ? validateJson(draft.parametersSchemaJson) : { ok: true, msg: '' };
  const sampleValid = draft ? validateJson(draft.samplePayloadJson) : { ok: true, msg: '' };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
      {/* Top Breadcrumb & App Header */}
      <div className="ch-page-head" style={{ marginBottom: 0 }}>
        <div>
          <div style={{ fontSize: 12, color: '#64748b', marginBottom: 4 }}>
            <button
              type="button"
              onClick={() => onNavigatePath('/registry')}
              style={{ background: 'none', border: 'none', padding: 0, color: 'var(--vc-brand)', fontWeight: 700, cursor: 'pointer' }}
            >
              Kho API &amp; Trích dẫn Hàm
            </button>{' '}
            / <span className="ch-code">{appCode}</span>
          </div>
          <div style={{ display: 'flex', alignItems: 'center', gap: 10, flexWrap: 'wrap' }}>
            <h1 className="ch-page-title" style={{ margin: 0 }}>{appInfo?.appName || appCode}</h1>
            <span className="ch-badge ch-badge-green">{appCode}</span>
            {appInfo?.category ? <span className="ch-badge ch-badge-slate">{appInfo.category}</span> : null}
          </div>
          <p className="ch-page-desc" style={{ marginTop: 4 }}>
            Không gian biên tập toàn trang cho API Citations, JSON Schema, chính sách phân quyền RBAC và nhật ký gọi API của {appCode}.
          </p>
        </div>
        <div className="ch-head-actions">
          <button type="button" className="ch-btn" onClick={() => onNavigatePath('/registry')}>
            ← Kho API 39 App
          </button>
          <button type="button" className="ch-btn ch-btn-soft" disabled={syncing} onClick={handleSync}>
            <SyncIcon size={15} />
            <span>{syncing ? 'Đang đồng bộ...' : `Đồng bộ ${appCode}`}</span>
          </button>
          <button type="button" className="ch-btn ch-btn-primary" onClick={startCreateNew}>
            <PlusIcon size={15} />
            <span>Thêm API mới</span>
          </button>
        </div>
      </div>

      {/* KPI Strip */}
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(190px, 1fr))', gap: 12 }}>
        <div className="ch-card" style={{ padding: '14px 16px' }}>
          <div className="ch-hint">Tổng API đã trích dẫn</div>
          <div style={{ fontSize: 24, fontWeight: 800, marginTop: 4 }}>{endpoints.length}</div>
          <div className="ch-hint">{endpoints.filter((e) => e.enabled !== false).length} đang bật cho Chatbot</div>
        </div>
        <div className="ch-card" style={{ padding: '14px 16px' }}>
          <div className="ch-hint">API Rủi ro Cao / Cần xác nhận</div>
          <div style={{ fontSize: 24, fontWeight: 800, marginTop: 4, color: highRiskCount > 0 ? '#ea580c' : '#00703c' }}>
            {highRiskCount}
          </div>
          <div className="ch-hint">{endpoints.filter((e) => e.requiresConfirmation).length} yêu cầu Confirm Card</div>
        </div>
        <div className="ch-card" style={{ padding: '14px 16px' }}>
          <div className="ch-hint">Chính sách RBAC áp dụng</div>
          <div style={{ fontSize: 24, fontWeight: 800, marginTop: 4 }}>{policies.length}</div>
          <div className="ch-hint">Kiểm soát gọi hàm theo vai trò</div>
        </div>
        <div className="ch-card" style={{ padding: '14px 16px' }}>
          <div className="ch-hint">Lượt gọi Chatbot ghi nhận</div>
          <div style={{ fontSize: 24, fontWeight: 800, marginTop: 4 }}>{events.length}</div>
          <div className="ch-hint">Đồng bộ gần nhất: {formatDateTime(appInfo?.lastSyncedAtUtc)}</div>
        </div>
      </div>

      {/* Tab Bar */}
      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
        <button
          type="button"
          className={`ch-btn ${tab === 'citations' ? 'ch-btn-primary' : 'ch-btn-soft'}`}
          onClick={() => setTab('citations')}
        >
          <ApiBookIcon size={15} />
          <span>API Citations &amp; JSON Schema Editor ({endpoints.length})</span>
        </button>
        <button
          type="button"
          className={`ch-btn ${tab === 'rbac' ? 'ch-btn-primary' : 'ch-btn-soft'}`}
          onClick={() => setTab('rbac')}
        >
          <ShieldUsersIcon size={15} />
          <span>Chính sách RBAC ({policies.length})</span>
        </button>
        <button
          type="button"
          className={`ch-btn ${tab === 'logs' ? 'ch-btn-primary' : 'ch-btn-soft'}`}
          onClick={() => setTab('logs')}
        >
          <ActivityRadarIcon size={15} />
          <span>Nhật ký Call Logs ({events.length})</span>
        </button>
      </div>

      {/* TAB 1: Full-Page Split API Citations & JSON Schema Editor */}
      {tab === 'citations' && (
        <div style={{ display: 'grid', gridTemplateColumns: 'minmax(270px, 340px) minmax(0, 1fr)', gap: 16, alignItems: 'start' }}>
          {/* Left: Searchable Endpoint List */}
          <aside className="ch-card" style={{ padding: 0, overflow: 'hidden' }}>
            <div className="ch-card-header" style={{ padding: '12px 14px' }}>
              <h3 className="ch-card-title" style={{ fontSize: 13.5 }}>Danh sách API ({filteredEndpoints.length})</h3>
            </div>
            <div style={{ padding: '10px 12px', borderBottom: '1px solid #f1f5f9', display: 'grid', gap: 8 }}>
              <div style={{ position: 'relative' }}>
                <span className="ch-sidebar-search-ico"><SearchIcon size={14} /></span>
                <input
                  type="search"
                  className="ch-sidebar-search"
                  value={epSearch}
                  onChange={(e) => setEpSearch(e.target.value)}
                  placeholder="Lọc đường dẫn, tên hàm..."
                />
              </div>
              <select className="ch-select" value={methodFilter} onChange={(e) => setMethodFilter(e.target.value)}>
                <option value="">Tất cả HTTP Method</option>
                <option value="GET">GET</option>
                <option value="POST">POST</option>
                <option value="PUT">PUT</option>
                <option value="DELETE">DELETE</option>
              </select>
            </div>
            <div style={{ maxHeight: 620, overflowY: 'auto', padding: 8, display: 'grid', gap: 6 }}>
              {filteredEndpoints.map((ep) => {
                const active = String(selectedId) === String(ep.id);
                return (
                  <button
                    key={ep.id}
                    type="button"
                    onClick={() => selectEndpoint(ep)}
                    style={{
                      textAlign: 'left',
                      padding: '10px 11px',
                      borderRadius: 8,
                      border: `1px solid ${active ? 'var(--vc-brand)' : '#e2e8f0'}`,
                      background: active ? '#ecfdf5' : '#ffffff',
                      cursor: 'pointer',
                      display: 'grid',
                      gap: 4
                    }}
                  >
                    <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 6 }}>
                      <span className={`ch-method ch-method-${String(ep.httpMethod || 'GET').toUpperCase()}`} style={{ fontSize: 10 }}>
                        {ep.httpMethod}
                      </span>
                      <RiskBadge level={ep.riskLevel} />
                    </div>
                    <div className="ch-code" style={{ fontSize: 11.5, wordBreak: 'break-all' }}>{ep.routeTemplate}</div>
                    <div style={{ fontSize: 12, color: '#334155', fontWeight: 600 }}>{ep.displayName || 'Chưa đặt tên'}</div>
                  </button>
                );
              })}
              {filteredEndpoints.length === 0 && (
                <div className="ch-empty" style={{ padding: 18 }}>
                  {loading ? 'Đang tải API...' : 'Không có API phù hợp.'}
                </div>
              )}
            </div>
          </aside>

          {/* Right: Spacious Full-Width Citation + JSON Schema Editor */}
          <section className="ch-card" style={{ padding: 18 }}>
            {draft ? (
              <form onSubmit={handleSaveEndpoint} style={{ display: 'grid', gap: 14 }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 10, flexWrap: 'wrap', borderBottom: '1px solid #e2e8f0', paddingBottom: 12 }}>
                  <div>
                    <h2 style={{ margin: 0, fontSize: 16.5, fontWeight: 800 }}>
                      {draft.id ? `${draft.httpMethod} ${draft.routeTemplate}` : `Thêm API mới cho ${appCode}`}
                    </h2>
                    <div className="ch-hint">
                      {draft.id ? `Cập nhật gần nhất: ${formatDateTime(draft.updatedAtUtc)}` : 'Khai báo endpoint, trích dẫn tiếng Việt & lược đồ JSON Schema'}
                    </div>
                  </div>
                  <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                    {draft.id && (
                      <button type="button" className="ch-btn ch-btn-danger ch-btn-sm" disabled={saving} onClick={handleDeleteEndpoint}>
                        Xóa API
                      </button>
                    )}
                    <button type="submit" className="ch-btn ch-btn-primary ch-btn-sm" disabled={saving}>
                      {saving ? 'Đang lưu...' : draft.id ? 'Lưu trích dẫn & Schema' : 'Tạo API mới'}
                    </button>
                  </div>
                </div>

                <div className="ch-form-grid-2">
                  <div className="ch-field">
                    <label className="ch-label">Phương thức HTTP *</label>
                    <select
                      className="ch-select"
                      value={draft.httpMethod}
                      onChange={(e) => setDraft((p) => ({ ...p, httpMethod: e.target.value }))}
                    >
                      <option value="GET">GET</option>
                      <option value="POST">POST</option>
                      <option value="PUT">PUT</option>
                      <option value="DELETE">DELETE</option>
                    </select>
                  </div>
                  <div className="ch-field">
                    <label className="ch-label">Đường dẫn API (Route Template) *</label>
                    <input
                      className="ch-input mono"
                      required
                      value={draft.routeTemplate}
                      onChange={(e) => setDraft((p) => ({ ...p, routeTemplate: e.target.value }))}
                      placeholder="/api/v1/..."
                    />
                  </div>
                </div>

                <div className="ch-form-grid-2">
                  <div className="ch-field">
                    <label className="ch-label">Tên hiển thị nghiệp vụ</label>
                    <input
                      className="ch-input"
                      value={draft.displayName}
                      onChange={(e) => setDraft((p) => ({ ...p, displayName: e.target.value }))}
                    />
                  </div>
                  <div className="ch-field">
                    <label className="ch-label">Mức rủi ro</label>
                    <select
                      className="ch-select"
                      value={draft.riskLevel}
                      onChange={(e) => setDraft((p) => ({ ...p, riskLevel: e.target.value }))}
                    >
                      <option value="Low">Thấp (Low)</option>
                      <option value="Medium">Trung bình (Medium)</option>
                      <option value="High">Cao (High)</option>
                      <option value="Critical">Nghiêm trọng (Critical)</option>
                    </select>
                  </div>
                </div>

                <div className="ch-field">
                  <label className="ch-label">Trích dẫn tác dụng hàm cho Chatbot (functionCitation) *</label>
                  <textarea
                    className="ch-textarea"
                    rows={3}
                    required
                    value={draft.functionCitation}
                    onChange={(e) => setDraft((p) => ({ ...p, functionCitation: e.target.value }))}
                    placeholder="Mô tả rõ hàm API này làm gì, khi nào Chatbot nên gọi, trả về dữ liệu gì..."
                  />
                </div>

                <div className="ch-form-grid-2">
                  <div className="ch-field">
                    <label className="ch-label">Vai trò yêu cầu (requiredRoles)</label>
                    <input
                      className="ch-input"
                      value={draft.requiredRoles}
                      onChange={(e) => setDraft((p) => ({ ...p, requiredRoles: e.target.value }))}
                      placeholder="VD: Admin,Manager"
                    />
                  </div>
                  <div className="ch-field">
                    <label className="ch-label">Nguồn tham chiếu (Controller / File)</label>
                    <input
                      className="ch-input"
                      value={draft.sourceReference}
                      onChange={(e) => setDraft((p) => ({ ...p, sourceReference: e.target.value }))}
                      placeholder="Controllers/..."
                    />
                  </div>
                </div>

                <div className="ch-field">
                  <label className="ch-label">Controller / Handler Action</label>
                  <input
                    className="ch-input mono"
                    value={draft.controllerAction}
                    onChange={(e) => setDraft((p) => ({ ...p, controllerAction: e.target.value }))}
                  />
                </div>

                {/* Side-by-side JSON Schema & Sample Payload Editor */}
                <div className="ch-form-grid-2">
                  <div className="ch-field">
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                      <label className="ch-label">JSON Schema tham số (parametersSchemaJson)</label>
                      <button
                        type="button"
                        className="ch-btn ch-btn-xs ch-btn-soft"
                        onClick={() => setDraft((p) => ({ ...p, parametersSchemaJson: prettyJson(p.parametersSchemaJson) }))}
                      >
                        Format JSON
                      </button>
                    </div>
                    <textarea
                      className="ch-textarea mono"
                      rows={9}
                      style={{ fontSize: 12, lineHeight: 1.5 }}
                      value={draft.parametersSchemaJson}
                      onChange={(e) => setDraft((p) => ({ ...p, parametersSchemaJson: e.target.value }))}
                    />
                    <div style={{ fontSize: 11.5, color: paramValid.ok ? '#00703c' : '#dc2626' }}>
                      {paramValid.msg}
                    </div>
                  </div>

                  <div className="ch-field">
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                      <label className="ch-label">Payload mẫu (samplePayloadJson)</label>
                      <button
                        type="button"
                        className="ch-btn ch-btn-xs ch-btn-soft"
                        onClick={() => setDraft((p) => ({ ...p, samplePayloadJson: prettyJson(p.samplePayloadJson) }))}
                      >
                        Format JSON
                      </button>
                    </div>
                    <textarea
                      className="ch-textarea mono"
                      rows={9}
                      style={{ fontSize: 12, lineHeight: 1.5 }}
                      value={draft.samplePayloadJson}
                      onChange={(e) => setDraft((p) => ({ ...p, samplePayloadJson: e.target.value }))}
                    />
                    <div style={{ fontSize: 11.5, color: sampleValid.ok ? '#00703c' : '#dc2626' }}>
                      {sampleValid.msg}
                    </div>
                  </div>
                </div>

                <div style={{ display: 'flex', gap: 20, flexWrap: 'wrap' }}>
                  <label style={{ display: 'inline-flex', alignItems: 'center', gap: 8, fontSize: 13, cursor: 'pointer' }}>
                    <input
                      type="checkbox"
                      checked={draft.requiresConfirmation}
                      onChange={(e) => setDraft((p) => ({ ...p, requiresConfirmation: e.target.checked }))}
                    />
                    <span>Bắt buộc Thẻ Xác Nhận trước khi Chatbot thực thi</span>
                  </label>
                  <label style={{ display: 'inline-flex', alignItems: 'center', gap: 8, fontSize: 13, cursor: 'pointer' }}>
                    <input
                      type="checkbox"
                      checked={draft.enabled}
                      onChange={(e) => setDraft((p) => ({ ...p, enabled: e.target.checked }))}
                    />
                    <span>Đang kích hoạt trong danh mục công cụ Chatbot</span>
                  </label>
                </div>
              </form>
            ) : (
              <div className="ch-empty">Chọn một API bên trái hoặc bấm "Thêm API mới" để biên tập.</div>
            )}
          </section>
        </div>
      )}

      {/* TAB 2: RBAC Policies */}
      {tab === 'rbac' && (
        <div style={{ display: 'grid', gap: 14 }}>
          <form onSubmit={handleCreatePolicy} className="ch-card" style={{ padding: 16 }}>
            <h3 className="ch-card-title" style={{ marginBottom: 12 }}>Thêm chính sách RBAC cho {appCode}</h3>
            <div className="ch-form-grid-2" style={{ gap: 10 }}>
              <div className="ch-field">
                <label className="ch-label">Vai trò (Role)</label>
                <input className="ch-input" required value={newPolicy.roleName} onChange={(e) => setNewPolicy({ ...newPolicy, roleName: e.target.value })} />
              </div>
              <div className="ch-field">
                <label className="ch-label">Pattern Đường dẫn API</label>
                <input className="ch-input mono" required value={newPolicy.routePattern} onChange={(e) => setNewPolicy({ ...newPolicy, routePattern: e.target.value })} />
              </div>
              <div className="ch-field">
                <label className="ch-label">HTTP Methods</label>
                <input className="ch-input mono" value={newPolicy.httpMethods} onChange={(e) => setNewPolicy({ ...newPolicy, httpMethods: e.target.value })} />
              </div>
              <div className="ch-field">
                <label className="ch-label">Hiệu lực (Effect)</label>
                <select className="ch-select" value={newPolicy.effect} onChange={(e) => setNewPolicy({ ...newPolicy, effect: e.target.value })}>
                  <option value="Allow">Allow (Cho phép)</option>
                  <option value="Deny">Deny (Từ chối)</option>
                </select>
              </div>
            </div>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginTop: 12, flexWrap: 'wrap', gap: 8 }}>
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 8, fontSize: 13 }}>
                <input type="checkbox" checked={newPolicy.requireConfirmation} onChange={(e) => setNewPolicy({ ...newPolicy, requireConfirmation: e.target.checked })} />
                <span>Yêu cầu Confirm Card</span>
              </label>
              <button type="submit" className="ch-btn ch-btn-primary ch-btn-sm">+ Lưu chính sách RBAC</button>
            </div>
          </form>

          <section className="ch-card">
            <div className="ch-table-wrap" data-no-row-detail="true">
              <table className="ch-table">
                <thead>
                  <tr>
                    <th>Vai trò</th>
                    <th>Ứng dụng</th>
                    <th>Pattern API</th>
                    <th>Methods</th>
                    <th>Hiệu lực</th>
                    <th>Confirm Card</th>
                    <th>Thao tác</th>
                  </tr>
                </thead>
                <tbody>
                  {policies.map((p) => {
                    const isDenyOnly = Boolean(p.deniedApiPatterns && !p.allowedApiPatterns);
                    return (
                      <tr key={p.id}>
                        <td><strong>{p.subjectKey || '—'}</strong></td>
                        <td><span className="ch-badge ch-badge-slate">{p.appScope || '*'}</span></td>
                        <td>
                          {p.allowedApiPatterns ? <div className="ch-code" style={{ color: '#00703c' }}>Cho phép: {p.allowedApiPatterns}</div> : null}
                          {p.deniedApiPatterns ? <div className="ch-code" style={{ color: '#dc2626', marginTop: p.allowedApiPatterns ? 4 : 0 }}>Chặn: {p.deniedApiPatterns}</div> : null}
                          {!p.allowedApiPatterns && !p.deniedApiPatterns ? <span className="ch-code">*</span> : null}
                        </td>
                        <td className="mono">{p.allowedMethods || '*'}</td>
                        <td>
                          <span className={`ch-badge ${p.isSuspended || isDenyOnly ? 'ch-badge-red' : 'ch-badge-green'}`}>
                            {p.isSuspended ? 'Đình chỉ' : isDenyOnly ? 'Deny' : 'Allow'}
                          </span>
                        </td>
                        <td>{p.requireConfirmForWrites ? 'Bắt buộc' : 'Không'}</td>
                        <td>
                          <button type="button" className="ch-btn ch-btn-xs ch-btn-danger" onClick={() => handleDeletePolicy(p)}>Xóa</button>
                        </td>
                      </tr>
                    );
                  })}
                  {policies.length === 0 && (
                    <tr><td colSpan={7} className="ch-empty">Chưa có chính sách RBAC riêng cho {appCode}.</td></tr>
                  )}
                </tbody>
              </table>
            </div>
          </section>
        </div>
      )}

      {/* TAB 3: Call Logs */}
      {tab === 'logs' && (
        <section className="ch-card">
          <div className="ch-table-wrap" data-no-row-detail="true">
            <table className="ch-table" style={{ minWidth: 940 }}>
              <thead>
                <tr>
                  <th>Thời điểm</th>
                  <th>Người dùng</th>
                  <th>Câu lệnh (Prompt)</th>
                  <th>API đích</th>
                  <th>Kết quả</th>
                  <th>Điểm rủi ro</th>
                  <th>Độ trễ</th>
                </tr>
              </thead>
              <tbody>
                {events.map((ev) => (
                  <tr key={ev.id}>
                    <td style={{ whiteSpace: 'nowrap', fontSize: 12, color: '#64748b' }}>{formatDateTime(ev.createdAtUtc)}</td>
                    <td>
                      <div className="ch-code">{ev.userEmail}</div>
                      <div className="ch-hint">{ev.userRoles || '—'}</div>
                    </td>
                    <td style={{ maxWidth: 320, whiteSpace: 'normal', lineHeight: 1.4 }}>{ev.promptText}</td>
                    <td>
                      <span className={`ch-method ch-method-${String(ev.httpMethod || 'GET').toUpperCase()}`} style={{ fontSize: 10, marginRight: 6 }}>
                        {ev.httpMethod || 'GET'}
                      </span>
                      <span className="ch-code" style={{ fontSize: 11.5 }}>{ev.targetApi || '—'}</span>
                    </td>
                    <td><OutcomeBadge outcome={ev.outcome} /></td>
                    <td><RiskScoreBar score={ev.riskScore} /></td>
                    <td style={{ whiteSpace: 'nowrap' }}>{ev.latencyMs ?? 0} ms</td>
                  </tr>
                ))}
                {events.length === 0 && (
                  <tr><td colSpan={7} className="ch-empty">Chưa có nhật ký gọi API nào cho {appCode}.</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </section>
      )}
    </div>
  );
}
