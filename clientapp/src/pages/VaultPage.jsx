import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { api, toList } from '../api/client.js';
import {
  ClockIcon,
  CopyIcon,
  ExternalLinkIcon,
  EyeIcon,
  EyeOffIcon,
  KeyVaultIcon,
  LinkIcon,
  PlusIcon,
  SearchIcon,
  SyncIcon,
  TerminalIcon
} from '../components/Icons.jsx';
import { DetailDrawer, Modal, formatDateTime } from '../components/DetailDrawer.jsx';

const EMPTY_KEY = {
  name: '',
  keyType: 'AI Provider',
  provider: 'Gemini',
  appCode: '*',
  rawSecret: '',
  endpointUrl: '',
  modelName: 'gemini-2.5-flash',
  priority: 1,
  rateLimitPerMin: 60,
  isActive: true
};

const TTL_PRESETS = [
  { key: '60', label: '1 giờ', minutes: 60 },
  { key: '1440', label: '24 giờ', minutes: 1440 },
  { key: '10080', label: '7 ngày', minutes: 10080 },
  { key: '43200', label: '30 ngày', minutes: 43200 },
  { key: 'custom', label: 'Tùy chọn ngày giờ', minutes: null }
];

const HTTP_METHODS = ['GET', 'POST', 'PUT', 'DELETE'];
const ROLE_OPTIONS = [
  { value: 'Viewer', label: 'Viewer (Chỉ xem & trích dẫn an toàn)' },
  { value: 'Staff', label: 'Staff (Nhân viên vận hành)' },
  { value: 'Manager', label: 'Manager (Quản lý nghiệp vụ)' },
  { value: 'Admin', label: 'Admin (Quản trị viên)' }
];

function toDatetimeLocalValue(dateObj) {
  const d = new Date(dateObj.getTime() - dateObj.getTimezoneOffset() * 60000);
  return d.toISOString().slice(0, 16);
}

function formatRemaining(seconds) {
  const s = Number(seconds) || 0;
  if (s <= 0) return 'Đã hết hạn';
  const days = Math.floor(s / 86400);
  const hours = Math.floor((s % 86400) / 3600);
  const mins = Math.floor((s % 3600) / 60);
  if (days > 0) return `Còn ${days} ngày ${hours} giờ`;
  if (hours > 0) return `Còn ${hours} giờ ${mins} phút`;
  if (mins > 0) return `Còn ${mins} phút`;
  return `Còn ${s} giây`;
}

function getMcpStatusMeta(tok) {
  if (tok.status === 'Revoked' || tok.isRevoked) {
    return { label: 'Đã thu hồi', cls: 'ch-badge-slate' };
  }
  if (tok.status === 'Expired' || (tok.remainingSeconds ?? 0) <= 0) {
    return { label: 'Hết hạn', cls: 'ch-badge-red' };
  }
  if (tok.status === 'QuotaExceeded') {
    return { label: 'Hết lượt', cls: 'ch-badge-orange' };
  }
  if ((tok.remainingSeconds ?? 0) < 86400) {
    return { label: 'Sắp hết hạn', cls: 'ch-badge-amber' };
  }
  return { label: 'Còn hạn', cls: 'ch-badge-green' };
}

function buildEmptyMcpForm() {
  return {
    name: '',
    recipientEmail: '',
    ttlPreset: '10080',
    customExpiresLocal: toDatetimeLocalValue(new Date(Date.now() + 7 * 86400000)),
    allApps: false,
    selectedApps: ['MiniDMS', 'MiniCSKH', 'MiniContract'],
    methods: ['GET'],
    allowedRoles: 'Viewer',
    maxCalls: 500
  };
}

export function VaultPage({ onToast }) {
  const [activeTab, setActiveTab] = useState(() => {
    const sp = new URLSearchParams(window.location.search);
    return sp.get('tab') === 'mcp-tokens' ? 'mcp-tokens' : 'vault-keys';
  });

  const [keys, setKeys] = useState([]);
  const [mcpTokens, setMcpTokens] = useState([]);
  const [apps, setApps] = useState([]);
  const [search, setSearch] = useState('');
  const [typeFilter, setTypeFilter] = useState('');
  const [mcpSearch, setMcpSearch] = useState('');
  const [mcpStatusFilter, setMcpStatusFilter] = useState('');
  const [loading, setLoading] = useState(true);
  const [busyId, setBusyId] = useState('');

  // Vault key detail drawer & modal
  const [drawerKey, setDrawerKey] = useState(null);
  const [modalOpen, setModalOpen] = useState(false);
  const [modalMode, setModalMode] = useState('create');
  const [editingId, setEditingId] = useState(null);
  const [form, setForm] = useState(EMPTY_KEY);
  const [showSecret, setShowSecret] = useState(false);

  // MCP Token create modal
  const [mcpCreateOpen, setMcpCreateOpen] = useState(false);
  const [mcpForm, setMcpForm] = useState(buildEmptyMcpForm);
  const [appPickerSearch, setAppPickerSearch] = useState('');

  // MCP Share Bundle modal
  const [shareBundle, setShareBundle] = useState(null);
  const [copiedField, setCopiedField] = useState('');

  // MCP Extend modal
  const [extendTarget, setExtendTarget] = useState(null);
  const [extendPreset, setExtendPreset] = useState('10080');
  const [extendCustomLocal, setExtendCustomLocal] = useState(() => toDatetimeLocalValue(new Date(Date.now() + 7 * 86400000)));
  const [extendReason, setExtendReason] = useState('');

  // MCP Revoke modal
  const [revokeTarget, setRevokeTarget] = useState(null);
  const [revokeReason, setRevokeReason] = useState('');

  const loadData = useCallback(async () => {
    setLoading(true);
    try {
      const [keyRes, appRes, mcpRes] = await Promise.all([
        api.getVaultKeys(),
        api.getRegistryApps().catch(() => []),
        api.getMcpTokens().catch(() => [])
      ]);
      setKeys(toList(keyRes));
      setApps(toList(appRes));
      setMcpTokens(toList(mcpRes));
    } catch (err) {
      onToast?.(err.message || 'Không tải được dữ liệu Kho Key & Token MCP.', 'error');
    } finally {
      setLoading(false);
    }
  }, [onToast]);

  useEffect(() => {
    loadData();
  }, [loadData]);

  const copyText = async (label, value, fieldKey) => {
    try {
      await navigator.clipboard.writeText(value);
      setCopiedField(fieldKey);
      onToast?.(`Đã sao chép ${label}.`, 'success');
      setTimeout(() => setCopiedField((prev) => (prev === fieldKey ? '' : prev)), 2200);
    } catch {
      onToast?.(`Không thể tự sao chép — vui lòng bôi đen ${label} để copy.`, 'error');
    }
  };

  // ==================== VAULT KEYS HANDLERS ====================

  const openCreateModal = () => {
    setModalMode('create');
    setEditingId(null);
    setForm(EMPTY_KEY);
    setShowSecret(false);
    setModalOpen(true);
  };

  const openRotateModal = (k) => {
    setModalMode('rotate');
    setEditingId(k.id);
    setForm({
      name: k.name || '',
      keyType: k.keyType || 'AI Provider',
      provider: k.provider || 'Gemini',
      appCode: k.appCode || '*',
      rawSecret: '',
      endpointUrl: k.endpointUrl || '',
      modelName: k.modelName || '',
      priority: k.priority ?? 1,
      rateLimitPerMin: k.rateLimitPerMin ?? 60,
      isActive: k.isActive !== false
    });
    setShowSecret(false);
    setModalOpen(true);
  };

  const handleSubmit = async (e) => {
    e.preventDefault();
    if (!form.name.trim()) {
      onToast?.('Vui lòng nhập tên nhận diện cho API Key / Token.', 'error');
      return;
    }
    if (modalMode === 'create' && !form.rawSecret.trim()) {
      onToast?.('Vui lòng nhập chuỗi khóa bí mật để mã hóa lưu trữ.', 'error');
      return;
    }
    setBusyId('saving');
    try {
      const payload = {
        ...form,
        priority: Number(form.priority) || 1,
        rateLimitPerMin: form.rateLimitPerMin === '' ? 60 : Math.max(0, Number(form.rateLimitPerMin)),
        rawSecret: form.rawSecret.trim() || undefined
      };
      if (modalMode === 'rotate' && editingId) {
        await api.updateVaultKey(editingId, payload);
        onToast?.(`Đã xoay vòng và cập nhật khóa "${form.name}" thành công.`, 'success');
      } else {
        await api.createVaultKey(payload);
        onToast?.(`Đã mã hóa và lưu khóa "${form.name}" vào Kho an toàn.`, 'success');
      }
      setModalOpen(false);
      await loadData();
    } catch (err) {
      onToast?.(err.message || 'Không thể lưu API Key / Token.', 'error');
    } finally {
      setBusyId('');
    }
  };

  const handleToggle = async (k) => {
    if (!k?.id || busyId) return;
    setBusyId(k.id);
    try {
      await api.toggleVaultKey(k.id);
      onToast?.(`Đã ${k.isActive ? 'tạm tắt' : 'kích hoạt'} khóa "${k.name}".`, 'success');
      await loadData();
    } catch (err) {
      onToast?.(err.message || 'Không thể đổi trạng thái khóa.', 'error');
    } finally {
      setBusyId('');
    }
  };

  const handleTest = async (k) => {
    if (!k?.id || busyId) return;
    setBusyId(`test-${k.id}`);
    try {
      const res = await api.testVaultKey(k.id);
      onToast?.(
        res?.detail || (res?.success ? `Kết nối "${k.name}" thành công (${res.status}).` : `Kiểm tra "${k.name}" thất bại.`),
        res?.success ? 'success' : 'error'
      );
      await loadData();
    } catch (err) {
      onToast?.(err.message || 'Kiểm tra kết nối khóa thất bại.', 'error');
    } finally {
      setBusyId('');
    }
  };

  const handleDelete = async (k) => {
    if (!k?.id || busyId) return;
    if (!window.confirm(`Xóa vĩnh viễn khóa "${k.name}" khỏi Kho Token & API Key?`)) return;
    setBusyId(`del-${k.id}`);
    try {
      await api.deleteVaultKey(k.id);
      onToast?.(`Đã xóa khóa "${k.name}".`, 'success');
      setDrawerKey(null);
      await loadData();
    } catch (err) {
      onToast?.(err.message || 'Không thể xóa khóa.', 'error');
    } finally {
      setBusyId('');
    }
  };

  // ==================== MCP TOKENS HANDLERS ====================

  const openMcpCreateModal = () => {
    setMcpForm(buildEmptyMcpForm());
    setAppPickerSearch('');
    setMcpCreateOpen(true);
  };

  const toggleMcpMethod = (method) => {
    setMcpForm((prev) => {
      const exists = prev.methods.includes(method);
      const next = exists ? prev.methods.filter((m) => m !== method) : [...prev.methods, method];
      return { ...prev, methods: next.length > 0 ? next : ['GET'] };
    });
  };

  const toggleMcpApp = (appCode) => {
    setMcpForm((prev) => {
      const exists = prev.selectedApps.includes(appCode);
      const next = exists ? prev.selectedApps.filter((a) => a !== appCode) : [...prev.selectedApps, appCode];
      return { ...prev, selectedApps: next };
    });
  };

  const handleCreateMcpToken = async (e) => {
    e.preventDefault();
    if (!mcpForm.name.trim()) {
      onToast?.('Vui lòng nhập tên Token MCP chia sẻ.', 'error');
      return;
    }
    if (!mcpForm.allApps && mcpForm.selectedApps.length === 0) {
      onToast?.('Vui lòng chọn ít nhất 1 ứng dụng hoặc chọn "Tất cả 39 app (*)".', 'error');
      return;
    }

    const payload = {
      name: mcpForm.name.trim(),
      recipientEmail: mcpForm.recipientEmail.trim() || 'partner@vinacore.vn',
      allowedApps: mcpForm.allApps ? '*' : mcpForm.selectedApps.join(','),
      allowedMethods: mcpForm.methods.join(','),
      allowedRoles: mcpForm.allowedRoles || 'Viewer',
      maxCalls: Math.max(0, Number(mcpForm.maxCalls) || 0)
    };

    if (mcpForm.ttlPreset === 'custom') {
      const dt = new Date(mcpForm.customExpiresLocal);
      if (Number.isNaN(dt.getTime()) || dt.getTime() <= Date.now()) {
        onToast?.('Thời gian hết hạn tùy chọn phải nằm trong tương lai.', 'error');
        return;
      }
      payload.expiresAtUtc = dt.toISOString();
    } else {
      payload.expiresInMinutes = Number(mcpForm.ttlPreset) || 1440;
    }

    setBusyId('mcp-creating');
    try {
      const created = await api.createMcpToken(payload);
      setMcpCreateOpen(false);
      setShareBundle({
        tokenId: created.token?.id,
        name: created.token?.name,
        recipientEmail: created.token?.recipientEmail,
        status: created.token?.status,
        expiresAtUtc: created.token?.expiresAtUtc,
        remainingSeconds: created.token?.remainingSeconds,
        allowedApps: created.token?.allowedApps,
        allowedMethods: created.token?.allowedMethods,
        allowedRoles: created.token?.allowedRoles,
        maxCalls: created.token?.maxCalls,
        usedCalls: created.token?.usedCalls,
        rawToken: created.rawToken,
        webChatLink: created.webChatLink,
        mcpEndpointUrl: created.mcpEndpointUrl,
        mcpClientConfigJson: created.mcpClientConfigJson
      });
      onToast?.(`Đã tạo Token MCP "${created.token?.name}" và gói liên kết chia sẻ.`, 'success');
      await loadData();
    } catch (err) {
      onToast?.(err.message || 'Không thể tạo Token MCP (vui lòng đăng nhập Quản trị viên).', 'error');
    } finally {
      setBusyId('');
    }
  };

  const handleOpenShareBundle = async (tok) => {
    if (!tok?.id || busyId) return;
    setBusyId(`share-${tok.id}`);
    try {
      const bundle = await api.getMcpShareBundle(tok.id);
      setShareBundle(bundle);
    } catch (err) {
      onToast?.(err.message || 'Không thể giải mã gói chia sẻ Token MCP (yêu cầu quyền Admin & Token đang còn hạn).', 'error');
    } finally {
      setBusyId('');
    }
  };

  const openExtendModal = (tok) => {
    setExtendTarget(tok);
    setExtendPreset('10080');
    const baseMs = Math.max(Date.now(), new Date(tok.expiresAtUtc).getTime());
    setExtendCustomLocal(toDatetimeLocalValue(new Date(baseMs + 7 * 86400000)));
    setExtendReason('');
  };

  const handleConfirmExtend = async (e) => {
    e.preventDefault();
    if (!extendTarget) return;
    const payload = { reason: extendReason.trim() || undefined };
    if (extendPreset === 'custom') {
      const dt = new Date(extendCustomLocal);
      if (Number.isNaN(dt.getTime()) || dt.getTime() <= Date.now()) {
        onToast?.('Thời gian hết hạn mới phải nằm trong tương lai.', 'error');
        return;
      }
      payload.newExpiresAtUtc = dt.toISOString();
    } else {
      payload.extendMinutes = Number(extendPreset) || 1440;
    }

    setBusyId(`ext-${extendTarget.id}`);
    try {
      await api.extendMcpToken(extendTarget.id, payload);
      onToast?.(`Đã gia hạn Token MCP "${extendTarget.name}" và ghi nhật ký RBAC.`, 'success');
      setExtendTarget(null);
      await loadData();
    } catch (err) {
      onToast?.(err.message || 'Không thể gia hạn Token MCP.', 'error');
    } finally {
      setBusyId('');
    }
  };

  const handleConfirmRevoke = async (e) => {
    e.preventDefault();
    if (!revokeTarget) return;
    setBusyId(`rev-${revokeTarget.id}`);
    try {
      await api.revokeMcpToken(revokeTarget.id, {
        reason: revokeReason.trim() || 'Thu hồi Token MCP bởi Quản trị viên'
      });
      onToast?.(`Đã thu hồi ngay lập tức Token MCP "${revokeTarget.name}".`, 'success');
      setRevokeTarget(null);
      setRevokeReason('');
      await loadData();
    } catch (err) {
      onToast?.(err.message || 'Không thể thu hồi Token MCP.', 'error');
    } finally {
      setBusyId('');
    }
  };

  const handleDeleteMcpToken = async (tok) => {
    if (!tok?.id || busyId) return;
    if (!window.confirm(`Xóa vĩnh viễn Token MCP "${tok.name}" (${tok.maskedToken})?`)) return;
    setBusyId(`del-mcp-${tok.id}`);
    try {
      await api.deleteMcpToken(tok.id);
      onToast?.(`Đã xóa Token MCP "${tok.name}".`, 'success');
      await loadData();
    } catch (err) {
      onToast?.(err.message || 'Không thể xóa Token MCP.', 'error');
    } finally {
      setBusyId('');
    }
  };

  // ==================== FILTERED LISTS ====================

  const q = search.trim().toLowerCase();
  const visibleKeys = keys.filter((k) => {
    if (typeFilter && String(k.keyType).toLowerCase() !== typeFilter.toLowerCase()) return false;
    if (q) {
      const hay = `${k.name} ${k.keyType} ${k.provider} ${k.appCode} ${k.modelName || ''} ${k.status}`.toLowerCase();
      if (!hay.includes(q)) return false;
    }
    return true;
  });

  const mq = mcpSearch.trim().toLowerCase();
  const visibleMcpTokens = mcpTokens.filter((t) => {
    if (mcpStatusFilter && t.status !== mcpStatusFilter) return false;
    if (mq) {
      const hay = `${t.name} ${t.recipientEmail} ${t.allowedApps} ${t.allowedMethods} ${t.allowedRoles} ${t.maskedToken}`.toLowerCase();
      if (!hay.includes(mq)) return false;
    }
    return true;
  });

  const filteredPickerApps = useMemo(() => {
    const sq = appPickerSearch.trim().toLowerCase();
    if (!sq) return apps;
    return apps.filter((a) => `${a.appCode} ${a.appName} ${a.category}`.toLowerCase().includes(sq));
  }, [apps, appPickerSearch]);

  const activeMcpCount = mcpTokens.filter((t) => t.status === 'Active').length;

  return (
    <div>
      <div className="ch-page-head">
        <div>
          <h1 className="ch-page-title">Kho Token &amp; AI API Key</h1>
          <p className="ch-page-desc">
            Quản lý khóa nhà cung cấp AI (AES-256-GCM) và cấp phát Token MCP Chatbot chia sẻ có thời hạn tự động thu hồi cho đối tác, IDE &amp; Web Portal.
          </p>
        </div>
        <div className="ch-head-actions">
          <button type="button" className="ch-btn" onClick={loadData} disabled={loading}>
            <SyncIcon size={15} />
            <span>Làm mới</span>
          </button>
          {activeTab === 'vault-keys' ? (
            <button type="button" className="ch-btn ch-btn-primary" onClick={openCreateModal}>
              <PlusIcon size={15} />
              <span>Thêm API Key / Token</span>
            </button>
          ) : (
            <button type="button" className="ch-btn ch-btn-primary" onClick={openMcpCreateModal}>
              <PlusIcon size={15} />
              <span>Tạo Token MCP Chia sẻ</span>
            </button>
          )}
        </div>
      </div>

      {/* 2 Crisp Tabs */}
      <div className="ch-tabs" role="tablist" aria-label="Phân mục Kho Token">
        <button
          type="button"
          role="tab"
          aria-selected={activeTab === 'vault-keys'}
          className={`ch-tab ${activeTab === 'vault-keys' ? 'active' : ''}`}
          onClick={() => setActiveTab('vault-keys')}
        >
          Khóa AI &amp; Service Token ({keys.length})
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={activeTab === 'mcp-tokens'}
          className={`ch-tab ${activeTab === 'mcp-tokens' ? 'active' : ''}`}
          onClick={() => setActiveTab('mcp-tokens')}
        >
          Token MCP Chia sẻ (Có hạn dùng) ({activeMcpCount}/{mcpTokens.length})
        </button>
      </div>

      {/* TAB 1: VAULT KEYS */}
      {activeTab === 'vault-keys' ? (
        <section className="ch-card">
          <div className="ch-toolbar">
            <div style={{ position: 'relative', flex: '1 1 260px', maxWidth: 400 }}>
              <span className="ch-sidebar-search-ico"><SearchIcon size={14} /></span>
              <input
                type="search"
                className="ch-input"
                style={{ width: '100%', paddingLeft: 32 }}
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                placeholder="Tìm theo tên khóa, nhà cung cấp hoặc ứng dụng..."
              />
            </div>
            <select className="ch-select" value={typeFilter} onChange={(e) => setTypeFilter(e.target.value)}>
              <option value="">Tất cả loại khóa</option>
              <option value="AI Provider">AI Provider</option>
              <option value="App Service Token">App Service Token</option>
            </select>
            <span className="ch-hint">Nhấp đúp vào một dòng để xem chi tiết cấu hình &amp; lịch sử xoay vòng</span>
          </div>

          <div className="ch-table-wrap">
            {visibleKeys.length === 0 ? (
              <div className="ch-empty">{loading ? 'Đang tải danh sách Kho Key...' : 'Chưa có khóa hoặc token nào phù hợp.'}</div>
            ) : (
              <table className="ch-table" style={{ minWidth: 1060 }}>
                <thead>
                  <tr>
                    <th>Tên khóa</th>
                    <th>Loại</th>
                    <th>Nhà cung cấp</th>
                    <th>Ứng dụng</th>
                    <th>Khóa che giấu</th>
                    <th>Ưu tiên</th>
                    <th>Giới hạn/phút</th>
                    <th>Trạng thái</th>
                    <th>Kiểm tra gần nhất</th>
                    <th style={{ width: 295 }}>Thao tác</th>
                  </tr>
                </thead>
                <tbody>
                  {visibleKeys.map((k) => (
                    <tr key={k.id} onDoubleClick={() => setDrawerKey(k)}>
                      <td>
                        <div style={{ fontWeight: 700, color: '#0f172a' }}>{k.name}</div>
                        {k.modelName ? <div className="ch-hint">{k.modelName}</div> : null}
                      </td>
                      <td>
                        <span className={`ch-badge ${String(k.keyType).includes('AI') ? 'ch-badge-green' : 'ch-badge-blue'}`}>
                          {k.keyType}
                        </span>
                      </td>
                      <td style={{ fontWeight: 600 }}>{k.provider}</td>
                      <td><span className="ch-badge ch-badge-slate">{k.appCode || '*'}</span></td>
                      <td><span className="ch-code">{k.maskedKey || '••••••••'}</span></td>
                      <td style={{ fontWeight: 700, fontVariantNumeric: 'tabular-nums' }}>#{k.priority}</td>
                      <td style={{ fontVariantNumeric: 'tabular-nums' }}>{k.rateLimitPerMin}/phút</td>
                      <td>
                        {k.isActive ? (
                          <span className="ch-badge ch-badge-green">{k.status || 'Hoạt động'}</span>
                        ) : (
                          <span className="ch-badge ch-badge-slate">Tạm tắt</span>
                        )}
                      </td>
                      <td>
                        {k.lastTestStatus ? (
                          <div>
                            <span className={`ch-badge ${String(k.lastTestStatus).toLowerCase().includes('ok') || String(k.lastTestStatus).toLowerCase().includes('pass') || String(k.lastTestStatus).toLowerCase().includes('thành') ? 'ch-badge-green' : 'ch-badge-amber'}`}>
                              {k.lastTestStatus}
                            </span>
                            <div className="ch-hint" style={{ marginTop: 2 }}>{formatDateTime(k.lastTestedAtUtc)}</div>
                          </div>
                        ) : (
                          <span className="ch-hint">Chưa kiểm tra</span>
                        )}
                      </td>
                      <td>
                        <div style={{ display: 'flex', gap: 5, flexWrap: 'wrap' }}>
                          <button
                            type="button"
                            className="ch-btn ch-btn-xs ch-btn-soft"
                            disabled={Boolean(busyId)}
                            onClick={(e) => { e.stopPropagation(); handleTest(k); }}
                          >
                            {busyId === `test-${k.id}` ? 'Đang thử...' : 'Kiểm tra kết nối'}
                          </button>
                          <button
                            type="button"
                            className="ch-btn ch-btn-xs"
                            disabled={Boolean(busyId)}
                            onClick={(e) => { e.stopPropagation(); handleToggle(k); }}
                          >
                            {k.isActive ? 'Tắt' : 'Bật'}
                          </button>
                          <button
                            type="button"
                            className="ch-btn ch-btn-xs"
                            onClick={(e) => { e.stopPropagation(); openRotateModal(k); }}
                          >
                            Xoay vòng Key
                          </button>
                          <button
                            type="button"
                            className="ch-btn ch-btn-xs ch-btn-danger"
                            disabled={Boolean(busyId)}
                            onClick={(e) => { e.stopPropagation(); handleDelete(k); }}
                          >
                            Xóa
                          </button>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </div>
        </section>
      ) : (
        /* TAB 2: EXPIRING SHAREABLE MCP TOKENS */
        <div>
          <div className="ch-banner" style={{ marginBottom: 16 }}>
            <div style={{ minWidth: 0 }}>
              <h2 className="ch-banner-title">Chia sẻ MCP Chatbot An toàn — Có Hạn Dùng &amp; Giới Hạn Phạm Vi</h2>
              <p className="ch-banner-desc">
                Mỗi Token MCP (<code className="ch-code">vc_mcp_...</code>) lưu bằng băm SHA-256 + mã hóa AES-256-GCM, tự động vô hiệu khi hết hạn hoặc vượt hạn mức. Người nhận dùng trực tiếp trên Web <code className="ch-code">/mcp-chat</code> hoặc gắn vào Antigravity / Claude Desktop / Cursor / VS Code qua chuẩn JSON-RPC 2.0 <code className="ch-code">/mcp</code>.
              </p>
            </div>
            <button type="button" className="ch-btn ch-btn-primary" onClick={openMcpCreateModal}>
              <PlusIcon size={15} />
              <span>Tạo Token MCP Chia sẻ</span>
            </button>
          </div>

          <section className="ch-card">
            <div className="ch-toolbar">
              <div style={{ position: 'relative', flex: '1 1 260px', maxWidth: 400 }}>
                <span className="ch-sidebar-search-ico"><SearchIcon size={14} /></span>
                <input
                  type="search"
                  className="ch-input"
                  style={{ width: '100%', paddingLeft: 32 }}
                  value={mcpSearch}
                  onChange={(e) => setMcpSearch(e.target.value)}
                  placeholder="Tìm theo tên token, email người nhận hoặc app..."
                />
              </div>
              <select className="ch-select" value={mcpStatusFilter} onChange={(e) => setMcpStatusFilter(e.target.value)}>
                <option value="">Tất cả trạng thái</option>
                <option value="Active">Còn hạn (Active)</option>
                <option value="Expired">Hết hạn (Expired)</option>
                <option value="QuotaExceeded">Hết lượt (QuotaExceeded)</option>
                <option value="Revoked">Đã thu hồi (Revoked)</option>
              </select>
              <span className="ch-hint">Mọi thao tác gia hạn &amp; thu hồi được ghi bất biến vào lịch sử RBAC</span>
            </div>

            <div className="ch-table-wrap">
              {visibleMcpTokens.length === 0 ? (
                <div className="ch-empty">{loading ? 'Đang tải danh sách Token MCP...' : 'Chưa có Token MCP nào phù hợp.'}</div>
              ) : (
                <table className="ch-table" style={{ minWidth: 1120 }}>
                  <thead>
                    <tr>
                      <th>Tên Token &amp; Người nhận</th>
                      <th>Token Che giấu</th>
                      <th>Phạm vi Ứng dụng / HTTP / Vai trò</th>
                      <th>Trạng thái</th>
                      <th>Thời hạn (Đếm ngược)</th>
                      <th>Lượt gọi</th>
                      <th style={{ width: 320 }}>Thao tác</th>
                    </tr>
                  </thead>
                  <tbody>
                    {visibleMcpTokens.map((t) => {
                      const st = getMcpStatusMeta(t);
                      const appChips = String(t.allowedApps || '*').split(',').map((s) => s.trim()).filter(Boolean);
                      const methodChips = String(t.allowedMethods || 'GET').split(',').map((s) => s.trim()).filter(Boolean);
                      const isActive = t.status === 'Active';
                      return (
                        <tr key={t.id} style={{ cursor: 'default' }}>
                          <td>
                            <div style={{ fontWeight: 700, color: '#0f172a' }}>{t.name}</div>
                            <div className="ch-hint">{t.recipientEmail} · Tạo bởi {t.createdBy}</div>
                            {t.revokedReason ? (
                              <div className="ch-hint" style={{ color: '#b91c1c', marginTop: 2 }}>Lý do thu hồi: {t.revokedReason}</div>
                            ) : null}
                          </td>
                          <td>
                            <span className="ch-code">{t.maskedToken}</span>
                          </td>
                          <td>
                            <div style={{ display: 'flex', gap: 4, flexWrap: 'wrap', marginBottom: 4 }}>
                              {appChips.slice(0, 4).map((app) => (
                                <span key={app} className="ch-badge ch-badge-green">
                                  {app === '*' ? 'Tất cả 39 app (*)' : app}
                                </span>
                              ))}
                              {appChips.length > 4 ? (
                                <span className="ch-badge ch-badge-slate">+{appChips.length - 4} app</span>
                              ) : null}
                            </div>
                            <div style={{ display: 'flex', gap: 4, flexWrap: 'wrap' }}>
                              {methodChips.map((m) => (
                                <span key={m} className={`ch-method ch-method-${m}`} style={{ minWidth: 40, fontSize: 10.5 }}>{m}</span>
                              ))}
                              <span className="ch-badge ch-badge-blue">{t.allowedRoles}</span>
                            </div>
                          </td>
                          <td>
                            <span className={`ch-badge ${st.cls}`}>{st.label}</span>
                          </td>
                          <td>
                            <div style={{ fontWeight: 700, fontSize: 12.5, color: isActive ? '#00703c' : '#b91c1c', display: 'inline-flex', alignItems: 'center', gap: 4 }}>
                              <ClockIcon size={13} />
                              <span>{t.isRevoked ? 'Đã khóa' : formatRemaining(t.remainingSeconds)}</span>
                            </div>
                            <div className="ch-hint" style={{ marginTop: 2 }}>Hết hạn: {formatDateTime(t.expiresAtUtc)}</div>
                          </td>
                          <td style={{ fontVariantNumeric: 'tabular-nums' }}>
                            <div style={{ fontWeight: 700 }}>
                              {t.usedCalls} / {t.maxCalls === 0 ? '∞' : t.maxCalls}
                            </div>
                            <div className="ch-hint">{t.lastUsedAtUtc ? `Gần nhất: ${formatDateTime(t.lastUsedAtUtc)}` : 'Chưa gọi lần nào'}</div>
                          </td>
                          <td>
                            <div style={{ display: 'flex', gap: 5, flexWrap: 'wrap' }}>
                              <button
                                type="button"
                                className="ch-btn ch-btn-xs ch-btn-soft"
                                disabled={Boolean(busyId) || !isActive}
                                title={isActive ? 'Giải mã & lấy Link Web Chatbot + JSON cấu hình MCP' : 'Chỉ lấy được liên kết khi Token còn hiệu lực'}
                                onClick={() => handleOpenShareBundle(t)}
                              >
                                <LinkIcon size={12} />
                                <span>{busyId === `share-${t.id}` ? 'Đang lấy...' : 'Lấy Link MCP'}</span>
                              </button>
                              <button
                                type="button"
                                className="ch-btn ch-btn-xs"
                                disabled={Boolean(busyId) || t.isRevoked}
                                onClick={() => openExtendModal(t)}
                              >
                                Gia hạn
                              </button>
                              <button
                                type="button"
                                className="ch-btn ch-btn-xs ch-btn-danger"
                                disabled={Boolean(busyId) || t.isRevoked}
                                onClick={() => { setRevokeTarget(t); setRevokeReason(''); }}
                              >
                                Thu hồi
                              </button>
                              <button
                                type="button"
                                className="ch-btn ch-btn-xs"
                                disabled={Boolean(busyId)}
                                onClick={() => handleDeleteMcpToken(t)}
                              >
                                Xóa
                              </button>
                            </div>
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              )}
            </div>
          </section>
        </div>
      )}

      {/* ==================== MODAL: CREATE / ROTATE VAULT KEY ==================== */}
      <Modal
        open={modalOpen}
        title={modalMode === 'rotate' ? `Xoay vòng & Cập nhật khóa — ${form.name}` : 'Thêm API Key / Token mới'}
        onClose={() => setModalOpen(false)}
        width={600}
        footer={
          <>
            <button type="button" className="ch-btn" onClick={() => setModalOpen(false)}>Hủy</button>
            <button type="button" className="ch-btn ch-btn-primary" disabled={busyId === 'saving'} onClick={handleSubmit}>
              {busyId === 'saving' ? 'Đang mã hóa & lưu...' : modalMode === 'rotate' ? 'Lưu xoay vòng Key' : 'Lưu vào Kho an toàn'}
            </button>
          </>
        }
      >
        <form onSubmit={handleSubmit} style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Tên khóa / Token *</label>
              <input
                className="ch-input"
                value={form.name}
                onChange={(e) => setForm((p) => ({ ...p, name: e.target.value }))}
                placeholder="VD: Gemini 2.5 Flash — Sản xuất"
              />
            </div>
            <div className="ch-field">
              <label className="ch-label">Phân loại *</label>
              <select
                className="ch-select"
                value={form.keyType}
                onChange={(e) => setForm((p) => ({ ...p, keyType: e.target.value }))}
              >
                <option value="AI Provider">AI Provider</option>
                <option value="App Service Token">App Service Token</option>
              </select>
            </div>
          </div>

          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Nhà cung cấp (Provider)</label>
              <input
                className="ch-input"
                value={form.provider}
                onChange={(e) => setForm((p) => ({ ...p, provider: e.target.value }))}
                placeholder="Gemini, OpenAI, MiniSSO, Internal..."
              />
            </div>
            <div className="ch-field">
              <label className="ch-label">Ứng dụng áp dụng</label>
              <select
                className="ch-select"
                value={form.appCode}
                onChange={(e) => setForm((p) => ({ ...p, appCode: e.target.value }))}
              >
                <option value="*">Toàn hệ thống (*)</option>
                {apps.map((a) => <option key={a.appCode} value={a.appCode}>{a.appCode} — {a.appName}</option>)}
              </select>
            </div>
          </div>

          <div className="ch-field">
            <label className="ch-label">
              {modalMode === 'rotate' ? 'Giá trị khóa bí mật mới (để trống nếu giữ nguyên)' : 'Giá trị khóa bí mật (Mã hóa AES-256-GCM) *'}
            </label>
            <div className="ch-secret-wrap">
              <input
                type={showSecret ? 'text' : 'password'}
                className="ch-input mono"
                autoComplete="new-password"
                value={form.rawSecret}
                onChange={(e) => setForm((p) => ({ ...p, rawSecret: e.target.value }))}
                placeholder="Nhập API Key hoặc Service Token..."
              />
              <button
                type="button"
                className="ch-secret-eye"
                onClick={() => setShowSecret((s) => !s)}
                title={showSecret ? 'Ẩn khóa bí mật' : 'Hiện khóa bí mật'}
                aria-label={showSecret ? 'Ẩn khóa bí mật' : 'Hiện khóa bí mật'}
              >
                {showSecret ? <EyeOffIcon size={16} /> : <EyeIcon size={16} />}
              </button>
            </div>
          </div>

          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Địa chỉ máy chủ (Endpoint URL)</label>
              <input
                className="ch-input"
                value={form.endpointUrl}
                onChange={(e) => setForm((p) => ({ ...p, endpointUrl: e.target.value }))}
                placeholder="https://generativelanguage.googleapis.com/..."
              />
            </div>
            <div className="ch-field">
              <label className="ch-label">Tên mô hình (Model Name)</label>
              <input
                className="ch-input"
                value={form.modelName}
                onChange={(e) => setForm((p) => ({ ...p, modelName: e.target.value }))}
                placeholder="gemini-2.5-flash"
              />
            </div>
          </div>

          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Thứ tự ưu tiên (1 = cao nhất)</label>
              <input
                type="number"
                className="ch-input"
                min={1}
                value={form.priority}
                onChange={(e) => setForm((p) => ({ ...p, priority: e.target.value }))}
              />
            </div>
            <div className="ch-field">
              <label className="ch-label">Giới hạn tần suất (lượt / phút)</label>
              <input
                type="number"
                className="ch-input"
                min={1}
                value={form.rateLimitPerMin}
                onChange={(e) => setForm((p) => ({ ...p, rateLimitPerMin: e.target.value }))}
              />
            </div>
          </div>

          <label style={{ display: 'inline-flex', alignItems: 'center', gap: 8, fontSize: 13, cursor: 'pointer' }}>
            <input
              type="checkbox"
              checked={form.isActive}
              onChange={(e) => setForm((p) => ({ ...p, isActive: e.target.checked }))}
            />
            <span>Kích hoạt sử dụng ngay sau khi lưu</span>
          </label>
        </form>
      </Modal>

      {/* ==================== MODAL: CREATE EXPIRING MCP TOKEN ==================== */}
      <Modal
        open={mcpCreateOpen}
        title="Tạo Token MCP Chia sẻ (Có hạn dùng)"
        onClose={() => setMcpCreateOpen(false)}
        width={680}
        footer={
          <>
            <button type="button" className="ch-btn" onClick={() => setMcpCreateOpen(false)}>Hủy</button>
            <button type="button" className="ch-btn ch-btn-primary" disabled={busyId === 'mcp-creating'} onClick={handleCreateMcpToken}>
              {busyId === 'mcp-creating' ? 'Đang khởi tạo Token...' : 'Tạo Token & Lấy Link MCP'}
            </button>
          </>
        }
      >
        <form onSubmit={handleCreateMcpToken} style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Tên Token MCP *</label>
              <input
                className="ch-input"
                value={mcpForm.name}
                onChange={(e) => setMcpForm((p) => ({ ...p, name: e.target.value }))}
                placeholder="VD: MCP Đối tác Đại lý — Tra cứu DMS 7 ngày"
              />
            </div>
            <div className="ch-field">
              <label className="ch-label">Email / Tên người nhận</label>
              <input
                className="ch-input"
                value={mcpForm.recipientEmail}
                onChange={(e) => setMcpForm((p) => ({ ...p, recipientEmail: e.target.value }))}
                placeholder="partner@company.vn"
              />
            </div>
          </div>

          {/* Expiry configuration */}
          <div className="ch-field">
            <label className="ch-label">Cấu hình thời gian hết hạn (Bắt buộc) *</label>
            <div className="ch-preset-row">
              {TTL_PRESETS.map((preset) => (
                <button
                  key={preset.key}
                  type="button"
                  className={`ch-preset-btn ${mcpForm.ttlPreset === preset.key ? 'active' : ''}`}
                  onClick={() => setMcpForm((p) => ({ ...p, ttlPreset: preset.key }))}
                >
                  {preset.label}
                </button>
              ))}
            </div>
            {mcpForm.ttlPreset === 'custom' ? (
              <div style={{ marginTop: 6 }}>
                <input
                  type="datetime-local"
                  className="ch-input"
                  style={{ width: '100%' }}
                  value={mcpForm.customExpiresLocal}
                  onChange={(e) => setMcpForm((p) => ({ ...p, customExpiresLocal: e.target.value }))}
                />
              </div>
            ) : null}
          </div>

          {/* Scope Apps */}
          <div className="ch-field">
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
              <label className="ch-label">Phạm vi Ứng dụng được phép truy cập *</label>
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontSize: 12.5, fontWeight: 600, cursor: 'pointer', color: '#00703c' }}>
                <input
                  type="checkbox"
                  checked={mcpForm.allApps}
                  onChange={(e) => setMcpForm((p) => ({ ...p, allApps: e.target.checked }))}
                />
                <span>Tất cả 39 app (*)</span>
              </label>
            </div>
            {!mcpForm.allApps ? (
              <div className="ch-app-picker">
                <input
                  type="search"
                  className="ch-input"
                  style={{ width: '100%', minHeight: 32, fontSize: 12.5, marginBottom: 8 }}
                  value={appPickerSearch}
                  onChange={(e) => setAppPickerSearch(e.target.value)}
                  placeholder={`Lọc trong ${apps.length} ứng dụng... (đã chọn ${mcpForm.selectedApps.length})`}
                />
                <div className="ch-app-picker-grid">
                  {filteredPickerApps.map((a) => {
                    const checked = mcpForm.selectedApps.includes(a.appCode);
                    return (
                      <label key={a.appCode} className={`ch-app-check ${checked ? 'checked' : ''}`}>
                        <input
                          type="checkbox"
                          checked={checked}
                          onChange={() => toggleMcpApp(a.appCode)}
                        />
                        <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{a.appCode}</span>
                      </label>
                    );
                  })}
                </div>
              </div>
            ) : (
              <div className="ch-hint">Token được phép tra cứu &amp; thực thi theo vai trò trên toàn bộ 39 ứng dụng VinaCore.</div>
            )}
          </div>

          {/* HTTP Methods + Role + MaxCalls */}
          <div className="ch-field">
            <label className="ch-label">Phương thức HTTP được phép (mặc định chỉ GET an toàn)</label>
            <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap' }}>
              {HTTP_METHODS.map((m) => (
                <label key={m} style={{ display: 'inline-flex', alignItems: 'center', gap: 6, cursor: 'pointer' }}>
                  <input
                    type="checkbox"
                    checked={mcpForm.methods.includes(m)}
                    onChange={() => toggleMcpMethod(m)}
                  />
                  <span className={`ch-method ch-method-${m}`}>{m}</span>
                </label>
              ))}
            </div>
          </div>

          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Vai trò hiệu lực (RBAC Scope)</label>
              <select
                className="ch-select"
                value={mcpForm.allowedRoles}
                onChange={(e) => setMcpForm((p) => ({ ...p, allowedRoles: e.target.value }))}
              >
                {ROLE_OPTIONS.map((r) => (
                  <option key={r.value} value={r.value}>{r.label}</option>
                ))}
              </select>
            </div>
            <div className="ch-field">
              <label className="ch-label">Giới hạn lượt gọi (0 = không giới hạn)</label>
              <input
                type="number"
                className="ch-input"
                min={0}
                value={mcpForm.maxCalls}
                onChange={(e) => setMcpForm((p) => ({ ...p, maxCalls: e.target.value }))}
              />
            </div>
          </div>
        </form>
      </Modal>

      {/* ==================== MODAL: ONE-CLICK SHARE BUNDLE ==================== */}
      <Modal
        open={Boolean(shareBundle)}
        title={`Gói Liên kết & Cấu hình MCP — ${shareBundle?.name || ''}`}
        onClose={() => setShareBundle(null)}
        width={680}
        footer={
          shareBundle ? (
            <>
              <a
                href={shareBundle.webChatLink}
                target="_blank"
                rel="noopener noreferrer"
                className="ch-btn ch-btn-soft"
                style={{ textDecoration: 'none' }}
              >
                <ExternalLinkIcon size={14} />
                <span>Mở thử trong tab mới</span>
              </a>
              <button type="button" className="ch-btn ch-btn-primary" onClick={() => setShareBundle(null)}>Hoàn tất</button>
            </>
          ) : null
        }
      >
        {shareBundle ? (
          <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
            <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center' }}>
              <span className="ch-badge ch-badge-green">Đang hiệu lực</span>
              <span className="ch-badge ch-badge-blue">Vai trò: {shareBundle.allowedRoles}</span>
              <span className="ch-badge ch-badge-slate">App: {shareBundle.allowedApps}</span>
              <span className="ch-badge ch-badge-amber">Hết hạn: {formatDateTime(shareBundle.expiresAtUtc)}</span>
            </div>

            {/* 1. Web Chat Link */}
            <div className="ch-share-box">
              <div className="ch-share-box-head">
                <strong style={{ fontSize: 13 }}>1. Link Web MCP Chatbot (Mở trực tiếp, không cần đăng nhập SSO)</strong>
                <div style={{ display: 'flex', gap: 6 }}>
                  <button
                    type="button"
                    className="ch-btn ch-btn-xs ch-btn-primary"
                    onClick={() => copyText('Link Web MCP Chatbot', shareBundle.webChatLink, 'webChatLink')}
                  >
                    <CopyIcon size={12} />
                    <span>{copiedField === 'webChatLink' ? 'Đã copy!' : 'Copy Link Web'}</span>
                  </button>
                  <a
                    href={shareBundle.webChatLink}
                    target="_blank"
                    rel="noopener noreferrer"
                    className="ch-btn ch-btn-xs ch-btn-soft"
                    style={{ textDecoration: 'none' }}
                  >
                    <ExternalLinkIcon size={12} />
                    <span>Mở thử</span>
                  </a>
                </div>
              </div>
              <input readOnly className="ch-input mono" style={{ width: '100%', fontSize: 12 }} value={shareBundle.webChatLink} />
            </div>

            {/* 2. MCP Server Endpoint + Bearer Token */}
            <div className="ch-share-box">
              <div className="ch-share-box-head">
                <strong style={{ fontSize: 13 }}>2. MCP Server URL &amp; Bearer Token (JSON-RPC 2.0)</strong>
                <div style={{ display: 'flex', gap: 6 }}>
                  <button
                    type="button"
                    className="ch-btn ch-btn-xs"
                    onClick={() => copyText('MCP Server URL', shareBundle.mcpEndpointUrl, 'mcpEndpointUrl')}
                  >
                    <CopyIcon size={12} />
                    <span>{copiedField === 'mcpEndpointUrl' ? 'Đã copy URL!' : 'Copy Endpoint URL'}</span>
                  </button>
                  <button
                    type="button"
                    className="ch-btn ch-btn-xs ch-btn-soft"
                    onClick={() => copyText('Bearer Token', shareBundle.rawToken, 'rawToken')}
                  >
                    <CopyIcon size={12} />
                    <span>{copiedField === 'rawToken' ? 'Đã copy Token!' : 'Copy Bearer Token'}</span>
                  </button>
                </div>
              </div>
              <input readOnly className="ch-input mono" style={{ width: '100%', fontSize: 12, marginBottom: 6 }} value={shareBundle.mcpEndpointUrl} />
              <div className="ch-hint">Bearer Token: <code className="ch-code">{shareBundle.rawToken}</code></div>
            </div>

            {/* 3. mcpServers JSON for Antigravity / Claude Desktop / Cursor / VS Code */}
            <div className="ch-share-box">
              <div className="ch-share-box-head">
                <strong style={{ fontSize: 13, display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                  <TerminalIcon size={14} />
                  <span>3. Cấu hình JSON mcpServers (Antigravity / Claude Desktop / Cursor / VS Code)</span>
                </strong>
                <button
                  type="button"
                  className="ch-btn ch-btn-xs ch-btn-primary"
                  onClick={() => copyText('JSON mcpServers', shareBundle.mcpClientConfigJson, 'mcpJson')}
                >
                  <CopyIcon size={12} />
                  <span>{copiedField === 'mcpJson' ? 'Đã copy JSON!' : 'Copy JSON'}</span>
                </button>
              </div>
              <pre className="ch-pre" style={{ fontSize: 11.5 }}>{shareBundle.mcpClientConfigJson}</pre>
            </div>
          </div>
        ) : null}
      </Modal>

      {/* ==================== MODAL: EXTEND EXPIRY ==================== */}
      <Modal
        open={Boolean(extendTarget)}
        title={`Gia hạn Token MCP — ${extendTarget?.name || ''}`}
        onClose={() => setExtendTarget(null)}
        width={520}
        footer={
          <>
            <button type="button" className="ch-btn" onClick={() => setExtendTarget(null)}>Hủy</button>
            <button type="button" className="ch-btn ch-btn-primary" disabled={Boolean(busyId)} onClick={handleConfirmExtend}>
              Xác nhận gia hạn
            </button>
          </>
        }
      >
        <form onSubmit={handleConfirmExtend} style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
          <div className="ch-hint">
            Hạn hiện tại: <strong>{formatDateTime(extendTarget?.expiresAtUtc)}</strong>
          </div>
          <div className="ch-field">
            <label className="ch-label">Chọn thời lượng gia hạn thêm</label>
            <div className="ch-preset-row">
              {TTL_PRESETS.map((p) => (
                <button
                  key={p.key}
                  type="button"
                  className={`ch-preset-btn ${extendPreset === p.key ? 'active' : ''}`}
                  onClick={() => setExtendPreset(p.key)}
                >
                  {p.minutes ? `+${p.label}` : p.label}
                </button>
              ))}
            </div>
          </div>
          {extendPreset === 'custom' ? (
            <div className="ch-field">
              <label className="ch-label">Thời điểm hết hạn mới</label>
              <input
                type="datetime-local"
                className="ch-input"
                value={extendCustomLocal}
                onChange={(e) => setExtendCustomLocal(e.target.value)}
              />
            </div>
          ) : null}
          <div className="ch-field">
            <label className="ch-label">Lý do gia hạn (ghi lịch sử RBAC)</label>
            <input
              className="ch-input"
              value={extendReason}
              onChange={(e) => setExtendReason(e.target.value)}
              placeholder="VD: Đối tác cần thêm 7 ngày hoàn tất kiểm thử tích hợp"
            />
          </div>
        </form>
      </Modal>

      {/* ==================== MODAL: REVOKE MCP TOKEN ==================== */}
      <Modal
        open={Boolean(revokeTarget)}
        title={`Thu hồi khẩn cấp Token MCP — ${revokeTarget?.name || ''}`}
        onClose={() => setRevokeTarget(null)}
        width={480}
        footer={
          <>
            <button type="button" className="ch-btn" onClick={() => setRevokeTarget(null)}>Hủy</button>
            <button type="button" className="ch-btn ch-btn-danger-solid" disabled={Boolean(busyId)} onClick={handleConfirmRevoke}>
              Thu hồi ngay lập tức
            </button>
          </>
        }
      >
        <form onSubmit={handleConfirmRevoke} style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
          <div style={{ fontSize: 13, color: '#334155', lineHeight: 1.5 }}>
            Sau khi thu hồi, mọi yêu cầu dùng Token <code className="ch-code">{revokeTarget?.maskedToken}</code> trên Web Chatbot và MCP Server sẽ bị chặn ngay lập tức (HTTP 401 <code className="ch-code">MCP_TOKEN_REVOKED</code>).
          </div>
          <div className="ch-field">
            <label className="ch-label">Lý do thu hồi *</label>
            <input
              className="ch-input"
              value={revokeReason}
              onChange={(e) => setRevokeReason(e.target.value)}
              placeholder="VD: Hoàn tất dự án / nghi ngờ rò rỉ liên kết"
            />
          </div>
        </form>
      </Modal>

      {/* Right-hand Detail Drawer (Vault Key) */}
      <DetailDrawer
        open={Boolean(drawerKey)}
        title={drawerKey?.name || 'Chi tiết khóa'}
        subtitle={drawerKey ? `${drawerKey.keyType} · ${drawerKey.provider}` : ''}
        onClose={() => setDrawerKey(null)}
        footer={
          drawerKey ? (
            <>
              <button type="button" className="ch-btn" onClick={() => { const k = drawerKey; setDrawerKey(null); openRotateModal(k); }}>
                Xoay vòng Key
              </button>
              <button type="button" className="ch-btn ch-btn-primary" onClick={() => handleTest(drawerKey)}>
                <KeyVaultIcon size={14} />
                <span>Kiểm tra kết nối</span>
              </button>
            </>
          ) : null
        }
      >
        {drawerKey ? (
          <div className="ch-kv-list">
            <div className="ch-kv-row"><span className="ch-kv-key">Mã định danh</span><span className="ch-kv-val mono">{drawerKey.id}</span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Khóa che giấu</span><span className="ch-kv-val"><span className="ch-code">{drawerKey.maskedKey}</span></span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Ứng dụng áp dụng</span><span className="ch-kv-val">{drawerKey.appCode}</span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Endpoint URL</span><span className="ch-kv-val">{drawerKey.endpointUrl || 'Mặc định theo nhà cung cấp'}</span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Mô hình AI</span><span className="ch-kv-val">{drawerKey.modelName || '—'}</span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Độ ưu tiên / Giới hạn</span><span className="ch-kv-val">#{drawerKey.priority} · {drawerKey.rateLimitPerMin} lượt/phút</span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Kết quả kiểm tra gần nhất</span><span className="ch-kv-val">{drawerKey.lastTestStatus || 'Chưa kiểm tra'} ({formatDateTime(drawerKey.lastTestedAtUtc)})</span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Lần xoay vòng gần nhất</span><span className="ch-kv-val">{formatDateTime(drawerKey.rotatedAtUtc)}</span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Cập nhật bởi</span><span className="ch-kv-val">{drawerKey.updatedBy} · {formatDateTime(drawerKey.updatedAtUtc)}</span></div>
          </div>
        ) : null}
      </DetailDrawer>
    </div>
  );
}
