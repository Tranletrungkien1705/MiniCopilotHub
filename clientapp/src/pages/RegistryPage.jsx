import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { api, toList } from '../api/client.js';
import { ApiBookIcon, PlusIcon, SearchIcon, SyncIcon } from '../components/Icons.jsx';
import { DetailDrawer, Modal, RiskBadge, formatDateTime, prettyJson } from '../components/DetailDrawer.jsx';

const EMPTY_ENDPOINT = {
  appCode: '',
  httpMethod: 'GET',
  routeTemplate: '/api/v1/',
  controllerAction: '',
  displayName: '',
  functionCitation: '',
  sourceReference: '',
  parametersSchemaJson: '{}',
  samplePayloadJson: '{}',
  requiredRoles: 'Admin,Manager',
  riskLevel: 'Low',
  requiresConfirmation: false,
  enabled: true
};

export function RegistryPage({ onToast }) {
  const [apps, setApps] = useState([]);
  const [endpoints, setEndpoints] = useState([]);
  const [selectedApp, setSelectedApp] = useState('ALL');
  const [appSearch, setAppSearch] = useState('');
  const [keyword, setKeyword] = useState('');
  const [methodFilter, setMethodFilter] = useState('');
  const [riskFilter, setRiskFilter] = useState('');
  const [loading, setLoading] = useState(true);
  const [syncingApp, setSyncingApp] = useState('');

  // Detail & inline edit drawer
  const [drawerItem, setDrawerItem] = useState(null);
  const [editDraft, setEditDraft] = useState(null);
  const [saving, setSaving] = useState(false);

  // Create modal
  const [createOpen, setCreateOpen] = useState(false);
  const [createDraft, setCreateDraft] = useState(EMPTY_ENDPOINT);

  const loadApps = useCallback(async () => {
    try {
      const data = await api.getRegistryApps();
      setApps(toList(data));
    } catch (err) {
      onToast?.(err.message || 'Không tải được danh sách ứng dụng nguồn.', 'error');
    }
  }, [onToast]);

  const loadEndpoints = useCallback(async () => {
    setLoading(true);
    try {
      const params = {};
      if (selectedApp && selectedApp !== 'ALL') params.appCode = selectedApp;
      if (methodFilter) {
        params.method = methodFilter;
        params.httpMethod = methodFilter;
      }
      if (riskFilter) params.riskLevel = riskFilter;
      if (keyword.trim()) {
        params.q = keyword.trim();
        params.search = keyword.trim();
      }
      const data = await api.getRegistryEndpoints(params);
      setEndpoints(toList(data));
    } catch (err) {
      onToast?.(err.message || 'Không tải được danh sách API & trích dẫn hàm.', 'error');
    } finally {
      setLoading(false);
    }
  }, [selectedApp, methodFilter, riskFilter, keyword, onToast]);

  useEffect(() => {
    loadApps();
  }, [loadApps]);

  useEffect(() => {
    const timer = setTimeout(() => { loadEndpoints(); }, 120);
    return () => clearTimeout(timer);
  }, [loadEndpoints]);

  const filteredApps = useMemo(() => {
    const q = appSearch.trim().toLowerCase();
    if (!q) return apps;
    return apps.filter((a) =>
      `${a.appCode} ${a.appName} ${a.category}`.toLowerCase().includes(q)
    );
  }, [apps, appSearch]);

  const visibleEndpoints = useMemo(() => {
    const q = keyword.trim().toLowerCase();
    return endpoints.filter((ep) => {
      if (selectedApp !== 'ALL' && ep.appCode !== selectedApp) return false;
      if (methodFilter && String(ep.httpMethod).toUpperCase() !== methodFilter) return false;
      if (riskFilter && String(ep.riskLevel).toLowerCase() !== riskFilter.toLowerCase()) return false;
      if (q) {
        const hay = `${ep.appCode} ${ep.routeTemplate} ${ep.displayName} ${ep.functionCitation} ${ep.controllerAction} ${ep.requiredRoles}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }, [endpoints, selectedApp, methodFilter, riskFilter, keyword]);

  const activeAppObj = apps.find((a) => a.appCode === selectedApp) || null;

  const handleSyncApp = async (appCode) => {
    const target = appCode && appCode !== 'ALL' ? appCode : (apps[0]?.appCode || 'MiniCopilotHub');
    setSyncingApp(target);
    try {
      const res = await api.syncRegistryApp(target);
      onToast?.(
        res?.message || `Đã đồng bộ ${target}: phát hiện ${res?.discoveredCount ?? 0} API (+${res?.addedCount ?? 0} mới, ${res?.updatedCount ?? 0} cập nhật).`,
        'success'
      );
      await Promise.all([loadApps(), loadEndpoints()]);
    } catch (err) {
      onToast?.(err.message || `Đồng bộ API từ ${target} thất bại.`, 'error');
    } finally {
      setSyncingApp('');
    }
  };

  const openDetail = (ep) => {
    setDrawerItem(ep);
    setEditDraft({
      appCode: ep.appCode || '',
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
      enabled: ep.enabled !== false
    });
  };

  const handleSaveDetail = async () => {
    if (!drawerItem?.id || !editDraft || saving) return;
    setSaving(true);
    try {
      await api.updateEndpoint(drawerItem.id, editDraft);
      onToast?.('Đã lưu cập nhật trích dẫn hàm API.', 'success');
      setDrawerItem(null);
      await Promise.all([loadApps(), loadEndpoints()]);
    } catch (err) {
      onToast?.(err.message || 'Không thể lưu cập nhật API.', 'error');
    } finally {
      setSaving(false);
    }
  };

  const handleDeleteEndpoint = async (ep) => {
    if (!ep?.id || saving) return;
    if (!window.confirm(`Xóa API "${ep.httpMethod} ${ep.routeTemplate}" khỏi kho trích dẫn?`)) return;
    setSaving(true);
    try {
      await api.deleteEndpoint(ep.id);
      onToast?.('Đã xóa API khỏi kho trích dẫn.', 'success');
      setDrawerItem(null);
      await Promise.all([loadApps(), loadEndpoints()]);
    } catch (err) {
      onToast?.(err.message || 'Không thể xóa API.', 'error');
    } finally {
      setSaving(false);
    }
  };

  const handleCreate = async (e) => {
    e.preventDefault();
    if (!createDraft.appCode.trim() || !createDraft.routeTemplate.trim() || !createDraft.functionCitation.trim()) {
      onToast?.('Vui lòng nhập đầy đủ Ứng dụng, Đường dẫn API và Trích dẫn tác dụng hàm.', 'error');
      return;
    }
    setSaving(true);
    try {
      await api.createEndpoint({
        ...createDraft,
        displayName: createDraft.displayName.trim() || `${createDraft.httpMethod} ${createDraft.routeTemplate}`
      });
      onToast?.('Đã thêm API & trích dẫn hàm mới.', 'success');
      setCreateOpen(false);
      setCreateDraft({ ...EMPTY_ENDPOINT, appCode: selectedApp !== 'ALL' ? selectedApp : (apps[0]?.appCode || 'MiniCopilotHub') });
      await Promise.all([loadApps(), loadEndpoints()]);
    } catch (err) {
      onToast?.(err.message || 'Không thể tạo API mới.', 'error');
    } finally {
      setSaving(false);
    }
  };

  const totalEndpointCount = apps.reduce((acc, a) => acc + (a.endpointCount || 0), 0) || endpoints.length;

  return (
    <div>
      <div className="ch-page-head">
        <div>
          <h1 className="ch-page-title">Kho API &amp; Trích dẫn Hàm</h1>
          <p className="ch-page-desc">
            Quản lý tập trung toàn bộ API từ 39 ứng dụng nguồn, trích dẫn rõ tác dụng nghiệp vụ bằng tiếng Việt để Chatbot hiểu và gọi đúng quyền.
          </p>
        </div>
        <div className="ch-head-actions">
          <button
            type="button"
            className="ch-btn ch-btn-soft"
            disabled={Boolean(syncingApp)}
            onClick={() => handleSyncApp(selectedApp)}
          >
            <SyncIcon size={15} />
            <span>
              {syncingApp
                ? `Đang đồng bộ ${syncingApp}...`
                : selectedApp !== 'ALL'
                  ? `Đồng bộ API từ ${selectedApp}`
                  : 'Đồng bộ API từ Source'}
            </span>
          </button>
          <button
            type="button"
            className="ch-btn ch-btn-primary"
            onClick={() => {
              setCreateDraft({
                ...EMPTY_ENDPOINT,
                appCode: selectedApp !== 'ALL' ? selectedApp : (apps[0]?.appCode || 'MiniCopilotHub')
              });
              setCreateOpen(true);
            }}
          >
            <PlusIcon size={15} />
            <span>Thêm API &amp; Trích dẫn hàm mới</span>
          </button>
        </div>
      </div>

      <div className="ch-registry-layout">
        {/* Left App Source Selector (all 39 apps) */}
        <aside className="ch-card">
          <div className="ch-card-header" style={{ padding: '12px 14px' }}>
            <h3 className="ch-card-title" style={{ fontSize: 13.5 }}>
              <ApiBookIcon size={15} />
              <span>Nguồn Ứng dụng ({apps.length})</span>
            </h3>
          </div>
          <div style={{ padding: '10px 10px 4px' }}>
            <div style={{ position: 'relative' }}>
              <span className="ch-sidebar-search-ico"><SearchIcon size={14} /></span>
              <input
                type="search"
                className="ch-sidebar-search"
                value={appSearch}
                onChange={(e) => setAppSearch(e.target.value)}
                placeholder="Lọc 39 ứng dụng..."
              />
            </div>
          </div>
          <div className="ch-app-list">
            <button
              type="button"
              className={`ch-app-item ${selectedApp === 'ALL' ? 'active' : ''}`}
              onClick={() => setSelectedApp('ALL')}
            >
              <span>Tất cả ứng dụng</span>
              <span className="ch-badge ch-badge-slate">{totalEndpointCount}</span>
            </button>
            {filteredApps.map((a) => (
              <button
                key={a.appCode}
                type="button"
                className={`ch-app-item ${selectedApp === a.appCode ? 'active' : ''}`}
                onClick={() => setSelectedApp(a.appCode)}
                title={`${a.appName} — ${a.baseUrl || ''}`}
              >
                <div style={{ minWidth: 0, overflow: 'hidden' }}>
                  <div style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{a.appCode}</div>
                  {a.category ? (
                    <div style={{ fontSize: 11, fontWeight: 400, color: '#64748b', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                      {a.category}
                    </div>
                  ) : null}
                </div>
                <span className="ch-badge ch-badge-green">{a.endpointCount ?? 0}</span>
              </button>
            ))}
          </div>
        </aside>

        {/* Right Endpoints Table */}
        <section className="ch-card" style={{ minWidth: 0 }}>
          <div className="ch-toolbar">
            <div style={{ position: 'relative', flex: '1 1 240px' }}>
              <span className="ch-sidebar-search-ico"><SearchIcon size={14} /></span>
              <input
                type="search"
                className="ch-input"
                style={{ width: '100%', paddingLeft: 32 }}
                value={keyword}
                onChange={(e) => setKeyword(e.target.value)}
                placeholder="Tìm theo đường dẫn, tên hàm hoặc trích dẫn tiếng Việt..."
              />
            </div>
            <select className="ch-select" value={methodFilter} onChange={(e) => setMethodFilter(e.target.value)}>
              <option value="">Tất cả Phương thức</option>
              <option value="GET">GET</option>
              <option value="POST">POST</option>
              <option value="PUT">PUT</option>
              <option value="DELETE">DELETE</option>
            </select>
            <select className="ch-select" value={riskFilter} onChange={(e) => setRiskFilter(e.target.value)}>
              <option value="">Tất cả Mức rủi ro</option>
              <option value="Low">Thấp (Low)</option>
              <option value="Medium">Trung bình (Medium)</option>
              <option value="High">Cao (High)</option>
              <option value="Critical">Nghiêm trọng (Critical)</option>
            </select>
            {activeAppObj ? (
              <button
                type="button"
                className="ch-btn ch-btn-sm ch-btn-soft"
                disabled={Boolean(syncingApp)}
                onClick={() => handleSyncApp(activeAppObj.appCode)}
              >
                <SyncIcon size={14} />
                <span>Đồng bộ {activeAppObj.appCode}</span>
              </button>
            ) : null}
          </div>

          <div className="ch-table-wrap">
            {visibleEndpoints.length === 0 ? (
              <div className="ch-empty">
                {loading ? 'Đang tải danh sách API & trích dẫn hàm...' : 'Không tìm thấy API nào phù hợp bộ lọc hiện tại.'}
              </div>
            ) : (
              <table className="ch-table" style={{ minWidth: 980 }}>
                <thead>
                  <tr>
                    <th style={{ width: 84 }}>Method</th>
                    <th style={{ minWidth: 210 }}>Đường dẫn (Route)</th>
                    <th style={{ width: 120 }}>Ứng dụng</th>
                    <th style={{ minWidth: 270 }}>Trích dẫn tác dụng hàm</th>
                    <th style={{ width: 140 }}>Quyền yêu cầu</th>
                    <th style={{ width: 110 }}>Mức rủi ro</th>
                    <th style={{ width: 100 }}>Trạng thái</th>
                    <th style={{ width: 135 }}>Thao tác</th>
                  </tr>
                </thead>
                <tbody>
                  {visibleEndpoints.map((ep) => (
                    <tr
                      key={ep.id}
                      onDoubleClick={() => openDetail(ep)}
                      title="Nhấp đúp dòng để mở khung chi tiết & sửa trích dẫn"
                    >
                      <td>
                        <span className={`ch-method ch-method-${String(ep.httpMethod || 'GET').toUpperCase()}`}>
                          {ep.httpMethod}
                        </span>
                      </td>
                      <td>
                        <div className="ch-code" style={{ display: 'inline-block', wordBreak: 'break-all' }}>{ep.routeTemplate}</div>
                        {ep.displayName ? <div className="ch-hint" style={{ marginTop: 2 }}>{ep.displayName}</div> : null}
                      </td>
                      <td>
                        <span className="ch-badge ch-badge-slate">{ep.appCode}</span>
                      </td>
                      <td style={{ lineHeight: 1.45, color: '#1e293b' }}>
                        {ep.functionCitation || <span className="ch-hint">Chưa có trích dẫn</span>}
                      </td>
                      <td>
                        <span style={{ fontSize: 12, color: '#334155' }}>{ep.requiredRoles || 'Mặc định'}</span>
                      </td>
                      <td><RiskBadge level={ep.riskLevel} /></td>
                      <td>
                        {ep.enabled !== false ? (
                          <span className="ch-badge ch-badge-green">Đang bật</span>
                        ) : (
                          <span className="ch-badge ch-badge-slate">Tạm tắt</span>
                        )}
                      </td>
                      <td>
                        <button
                          type="button"
                          className="ch-btn ch-btn-xs ch-btn-soft"
                          onClick={(e) => {
                            e.stopPropagation();
                            openDetail(ep);
                          }}
                        >
                          Chi tiết / Sửa trích dẫn
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </div>
          <div style={{ padding: '10px 16px', borderTop: '1px solid #f1f5f9', display: 'flex', justifyContent: 'space-between', alignItems: 'center', fontSize: 12, color: '#64748b' }}>
            <span>Hiển thị {visibleEndpoints.length} API · Mẹo: nhấp đúp vào bất kỳ dòng nào để xem &amp; sửa trích dẫn nhanh</span>
            {activeAppObj?.lastSyncedAtUtc ? <span>Đồng bộ gần nhất: {formatDateTime(activeAppObj.lastSyncedAtUtc)}</span> : null}
          </div>
        </section>
      </div>

      {/* Right-hand Detail & Inline Edit Drawer */}
      <DetailDrawer
        open={Boolean(drawerItem && editDraft)}
        title={drawerItem ? `${drawerItem.httpMethod} ${drawerItem.routeTemplate}` : ''}
        subtitle={drawerItem ? `Ứng dụng: ${drawerItem.appCode} · Cập nhật: ${formatDateTime(drawerItem.updatedAtUtc)}` : ''}
        onClose={() => setDrawerItem(null)}
        footer={
          drawerItem ? (
            <>
              <button
                type="button"
                className="ch-btn ch-btn-danger"
                style={{ marginRight: 'auto' }}
                disabled={saving}
                onClick={() => handleDeleteEndpoint(drawerItem)}
              >
                Xóa API
              </button>
              <button type="button" className="ch-btn" onClick={() => setDrawerItem(null)}>Hủy</button>
              <button type="button" className="ch-btn ch-btn-primary" disabled={saving} onClick={handleSaveDetail}>
                {saving ? 'Đang lưu...' : 'Lưu trích dẫn'}
              </button>
            </>
          ) : null
        }
      >
        {editDraft ? (
          <>
            <div className="ch-form-grid-2">
              <div className="ch-field">
                <label className="ch-label">Tên hiển thị nghiệp vụ</label>
                <input
                  className="ch-input"
                  value={editDraft.displayName}
                  onChange={(e) => setEditDraft((p) => ({ ...p, displayName: e.target.value }))}
                />
              </div>
              <div className="ch-field">
                <label className="ch-label">Mức rủi ro</label>
                <select
                  className="ch-select"
                  value={editDraft.riskLevel}
                  onChange={(e) => setEditDraft((p) => ({ ...p, riskLevel: e.target.value }))}
                >
                  <option value="Low">Thấp (Low)</option>
                  <option value="Medium">Trung bình (Medium)</option>
                  <option value="High">Cao (High)</option>
                  <option value="Critical">Nghiêm trọng (Critical)</option>
                </select>
              </div>
            </div>

            <div className="ch-field">
              <label className="ch-label">Trích dẫn tác dụng hàm (functionCitation)</label>
              <textarea
                className="ch-textarea"
                rows={4}
                value={editDraft.functionCitation}
                onChange={(e) => setEditDraft((p) => ({ ...p, functionCitation: e.target.value }))}
                placeholder="Mô tả rõ hàm API này làm gì, khi nào Chatbot nên gọi và tác động dữ liệu..."
              />
            </div>

            <div className="ch-form-grid-2">
              <div className="ch-field">
                <label className="ch-label">Nguồn tham chiếu (sourceReference)</label>
                <input
                  className="ch-input"
                  value={editDraft.sourceReference}
                  onChange={(e) => setEditDraft((p) => ({ ...p, sourceReference: e.target.value }))}
                />
              </div>
              <div className="ch-field">
                <label className="ch-label">Vai trò yêu cầu (requiredRoles)</label>
                <input
                  className="ch-input"
                  value={editDraft.requiredRoles}
                  onChange={(e) => setEditDraft((p) => ({ ...p, requiredRoles: e.target.value }))}
                  placeholder="VD: Admin,Manager"
                />
              </div>
            </div>

            <div className="ch-field">
              <label className="ch-label">Controller / Handler nguồn</label>
              <input
                className="ch-input"
                value={editDraft.controllerAction}
                onChange={(e) => setEditDraft((p) => ({ ...p, controllerAction: e.target.value }))}
              />
            </div>

            <div className="ch-field">
              <label className="ch-label">Lược đồ tham số (parametersSchemaJson)</label>
              <textarea
                className="ch-textarea mono"
                rows={4}
                style={{ fontSize: 12 }}
                value={editDraft.parametersSchemaJson}
                onChange={(e) => setEditDraft((p) => ({ ...p, parametersSchemaJson: e.target.value }))}
              />
            </div>

            <div className="ch-field">
              <label className="ch-label">Dữ liệu mẫu (samplePayloadJson)</label>
              <textarea
                className="ch-textarea mono"
                rows={4}
                style={{ fontSize: 12 }}
                value={editDraft.samplePayloadJson}
                onChange={(e) => setEditDraft((p) => ({ ...p, samplePayloadJson: e.target.value }))}
              />
              <details style={{ marginTop: 4 }}>
                <summary className="ch-hint" style={{ cursor: 'pointer' }}>Xem định dạng JSON chuẩn</summary>
                <pre className="ch-pre" style={{ marginTop: 6 }}>{prettyJson(editDraft.samplePayloadJson)}</pre>
              </details>
            </div>

            <div style={{ display: 'flex', gap: 18, flexWrap: 'wrap', paddingTop: 4 }}>
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 8, fontSize: 13, cursor: 'pointer' }}>
                <input
                  type="checkbox"
                  checked={editDraft.requiresConfirmation}
                  onChange={(e) => setEditDraft((p) => ({ ...p, requiresConfirmation: e.target.checked }))}
                />
                <span>Bắt buộc xác nhận trước khi thực thi</span>
              </label>
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 8, fontSize: 13, cursor: 'pointer' }}>
                <input
                  type="checkbox"
                  checked={editDraft.enabled}
                  onChange={(e) => setEditDraft((p) => ({ ...p, enabled: e.target.checked }))}
                />
                <span>Đang kích hoạt cho Chatbot</span>
              </label>
            </div>
          </>
        ) : null}
      </DetailDrawer>

      {/* Create New API Modal */}
      <Modal
        open={createOpen}
        title="Thêm API & Trích dẫn hàm mới"
        onClose={() => setCreateOpen(false)}
        width={660}
        footer={
          <>
            <button type="button" className="ch-btn" onClick={() => setCreateOpen(false)}>Hủy</button>
            <button type="button" className="ch-btn ch-btn-primary" disabled={saving} onClick={handleCreate}>
              {saving ? 'Đang lưu...' : 'Tạo API mới'}
            </button>
          </>
        }
      >
        <form onSubmit={handleCreate} style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Ứng dụng nguồn *</label>
              <select
                className="ch-select"
                value={createDraft.appCode}
                onChange={(e) => setCreateDraft((p) => ({ ...p, appCode: e.target.value }))}
              >
                {apps.map((a) => (
                  <option key={a.appCode} value={a.appCode}>{a.appCode} — {a.appName}</option>
                ))}
                {apps.length === 0 ? <option value="MiniCopilotHub">MiniCopilotHub</option> : null}
              </select>
            </div>
            <div className="ch-field">
              <label className="ch-label">Phương thức HTTP *</label>
              <select
                className="ch-select"
                value={createDraft.httpMethod}
                onChange={(e) => setCreateDraft((p) => ({ ...p, httpMethod: e.target.value }))}
              >
                <option value="GET">GET</option>
                <option value="POST">POST</option>
                <option value="PUT">PUT</option>
                <option value="DELETE">DELETE</option>
              </select>
            </div>
          </div>

          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Đường dẫn API (Route) *</label>
              <input
                className="ch-input"
                value={createDraft.routeTemplate}
                onChange={(e) => setCreateDraft((p) => ({ ...p, routeTemplate: e.target.value }))}
                placeholder="/api/v1/..."
              />
            </div>
            <div className="ch-field">
              <label className="ch-label">Tên hiển thị nghiệp vụ</label>
              <input
                className="ch-input"
                value={createDraft.displayName}
                onChange={(e) => setCreateDraft((p) => ({ ...p, displayName: e.target.value }))}
                placeholder="VD: Tra cứu danh sách tài liệu"
              />
            </div>
          </div>

          <div className="ch-field">
            <label className="ch-label">Trích dẫn tác dụng hàm (tiếng Việt) *</label>
            <textarea
              className="ch-textarea"
              rows={3}
              value={createDraft.functionCitation}
              onChange={(e) => setCreateDraft((p) => ({ ...p, functionCitation: e.target.value }))}
              placeholder="Mô tả chi tiết tác dụng nghiệp vụ để Chatbot trích dẫn chính xác..."
            />
          </div>

          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Vai trò được phép</label>
              <input
                className="ch-input"
                value={createDraft.requiredRoles}
                onChange={(e) => setCreateDraft((p) => ({ ...p, requiredRoles: e.target.value }))}
              />
            </div>
            <div className="ch-field">
              <label className="ch-label">Mức rủi ro</label>
              <select
                className="ch-select"
                value={createDraft.riskLevel}
                onChange={(e) => setCreateDraft((p) => ({ ...p, riskLevel: e.target.value }))}
              >
                <option value="Low">Thấp (Low)</option>
                <option value="Medium">Trung bình (Medium)</option>
                <option value="High">Cao (High)</option>
                <option value="Critical">Nghiêm trọng (Critical)</option>
              </select>
            </div>
          </div>

          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Nguồn tham chiếu (file / module)</label>
              <input
                className="ch-input"
                value={createDraft.sourceReference}
                onChange={(e) => setCreateDraft((p) => ({ ...p, sourceReference: e.target.value }))}
                placeholder="VD: Controllers/DocumentController.cs"
              />
            </div>
            <div className="ch-field">
              <label className="ch-label">Lược đồ tham số (JSON)</label>
              <input
                className="ch-input mono"
                value={createDraft.parametersSchemaJson}
                onChange={(e) => setCreateDraft((p) => ({ ...p, parametersSchemaJson: e.target.value }))}
              />
            </div>
          </div>

          <label style={{ display: 'inline-flex', alignItems: 'center', gap: 8, fontSize: 13, cursor: 'pointer' }}>
            <input
              type="checkbox"
              checked={createDraft.requiresConfirmation}
              onChange={(e) => setCreateDraft((p) => ({ ...p, requiresConfirmation: e.target.checked }))}
            />
            <span>Yêu cầu Thẻ Xác Nhận trước khi Chatbot thực thi lệnh ghi</span>
          </label>
        </form>
      </Modal>
    </div>
  );
}
