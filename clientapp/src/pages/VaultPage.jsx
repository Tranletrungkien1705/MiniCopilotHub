import React, { useCallback, useEffect, useState } from 'react';
import { api, toList } from '../api/client.js';
import { EyeIcon, EyeOffIcon, KeyVaultIcon, PlusIcon, SearchIcon, SyncIcon } from '../components/Icons.jsx';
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

export function VaultPage({ onToast }) {
  const [keys, setKeys] = useState([]);
  const [apps, setApps] = useState([]);
  const [search, setSearch] = useState('');
  const [typeFilter, setTypeFilter] = useState('');
  const [loading, setLoading] = useState(true);
  const [busyId, setBusyId] = useState('');

  // Detail drawer
  const [drawerKey, setDrawerKey] = useState(null);

  // Create / Rotate modal
  const [modalOpen, setModalOpen] = useState(false);
  const [modalMode, setModalMode] = useState('create'); // create | rotate
  const [editingId, setEditingId] = useState(null);
  const [form, setForm] = useState(EMPTY_KEY);
  const [showSecret, setShowSecret] = useState(false);

  const loadData = useCallback(async () => {
    setLoading(true);
    try {
      const [keyRes, appRes] = await Promise.all([
        api.getVaultKeys(),
        api.getRegistryApps().catch(() => [])
      ]);
      setKeys(toList(keyRes));
      setApps(toList(appRes));
    } catch (err) {
      onToast?.(err.message || 'Không tải được danh sách Kho Key & Token.', 'error');
    } finally {
      setLoading(false);
    }
  }, [onToast]);

  useEffect(() => {
    loadData();
  }, [loadData]);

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
        rateLimitPerMin: Number(form.rateLimitPerMin) || 60,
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

  const q = search.trim().toLowerCase();
  const visibleKeys = keys.filter((k) => {
    if (typeFilter && String(k.keyType).toLowerCase() !== typeFilter.toLowerCase()) return false;
    if (q) {
      const hay = `${k.name} ${k.keyType} ${k.provider} ${k.appCode} ${k.modelName || ''} ${k.status}`.toLowerCase();
      if (!hay.includes(q)) return false;
    }
    return true;
  });

  return (
    <div>
      <div className="ch-page-head">
        <div>
          <h1 className="ch-page-title">Kho Token &amp; AI API Key</h1>
          <p className="ch-page-desc">
            Lưu trữ tập trung khóa nhà cung cấp AI và Token dịch vụ ứng dụng với chuẩn mã hóa AES-256-GCM. Không bao giờ hiển thị khóa gốc sau khi lưu.
          </p>
        </div>
        <div className="ch-head-actions">
          <button type="button" className="ch-btn" onClick={loadData} disabled={loading}>
            <SyncIcon size={15} />
            <span>Làm mới</span>
          </button>
          <button type="button" className="ch-btn ch-btn-primary" onClick={openCreateModal}>
            <PlusIcon size={15} />
            <span>Thêm API Key / Token</span>
          </button>
        </div>
      </div>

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

      {/* Create / Rotate Modal */}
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

      {/* Right-hand Detail Drawer */}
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
