import React, { useCallback, useEffect, useState } from 'react';
import { api, toList } from '../api/client.js';
import { CheckCircleIcon, LockIcon, PlusIcon, SearchIcon, ShieldUsersIcon, SyncIcon } from '../components/Icons.jsx';
import { DetailDrawer, Modal, RiskBadge, RiskScoreBar, formatDateTime, prettyJson } from '../components/DetailDrawer.jsx';

const EMPTY_POLICY = {
  subjectType: 'Role',
  subjectKey: '',
  displayName: '',
  appScope: '*',
  allowedMethods: 'GET,POST',
  allowedApiPatterns: '/api/v1/*',
  deniedApiPatterns: '',
  dailyQuota: 200,
  requireConfirmForWrites: true,
  isSuspended: false,
  suspendReason: ''
};

export function RbacPage({ onToast }) {
  const [subTab, setSubTab] = useState('accounts'); // accounts | policies | simulator
  const [accounts, setAccounts] = useState([]);
  const [policies, setPolicies] = useState([]);
  const [history, setHistory] = useState([]);
  const [apps, setApps] = useState([]);
  const [search, setSearch] = useState('');
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);

  // Detail drawer (for any double-clicked row across all 3 tables)
  const [drawerData, setDrawerData] = useState(null);

  // Assign Role modal
  const [assignModal, setAssignModal] = useState(null);
  const [assignForm, setAssignForm] = useState({ roles: 'Manager', appScope: '*', reason: '' });

  // Policy Create/Edit modal
  const [policyModalOpen, setPolicyModalOpen] = useState(false);
  const [editingPolicyId, setEditingPolicyId] = useState(null);
  const [policyForm, setPolicyForm] = useState(EMPTY_POLICY);

  // Simulator
  const [simForm, setSimForm] = useState({
    email: '',
    rolesText: 'Staff',
    appCode: 'MiniDMS',
    httpMethod: 'POST',
    routeTemplate: '/api/v1/documents'
  });
  const [simResult, setSimResult] = useState(null);

  const loadAll = useCallback(async () => {
    setLoading(true);
    try {
      const [accRes, polRes, histRes, appRes] = await Promise.all([
        api.getRbacAccounts(),
        api.getRbacPolicies(),
        api.getRbacHistory(),
        api.getRegistryApps().catch(() => [])
      ]);
      const accList = toList(accRes);
      setAccounts(accList);
      setPolicies(toList(polRes));
      setHistory(toList(histRes));
      setApps(toList(appRes));
      if (accList.length > 0) {
        setSimForm((prev) => (prev.email ? prev : { ...prev, email: accList[0].email, rolesText: accList[0].roles || 'Staff' }));
      }
    } catch (err) {
      onToast?.(err.message || 'Không tải được dữ liệu phân quyền.', 'error');
    } finally {
      setLoading(false);
    }
  }, [onToast]);

  useEffect(() => {
    loadAll();
  }, [loadAll]);

  const openAssignModal = (acc) => {
    setAssignModal(acc);
    setAssignForm({
      roles: acc.roles || 'Staff',
      appScope: '*',
      reason: 'Cập nhật phân quyền nghiệp vụ từ Trung tâm Quản trị AI'
    });
  };

  const handleAssignRole = async (e) => {
    e.preventDefault();
    if (!assignModal?.email || busy) return;
    setBusy(true);
    try {
      await api.assignAccountRole(assignModal.email, assignForm);
      onToast?.(`Đã cập nhật vai trò "${assignForm.roles}" cho ${assignModal.email}.`, 'success');
      setAssignModal(null);
      await loadAll();
    } catch (err) {
      onToast?.(err.message || 'Không thể gán vai trò cho tài khoản.', 'error');
    } finally {
      setBusy(false);
    }
  };

  const handleToggleAccountChatbot = async (acc) => {
    if (!acc?.email || busy) return;
    setBusy(true);
    try {
      if (acc.isChatbotSuspended) {
        // Re-enable via matching user policy or assignRole/unsuspend
        const userPol = policies.find((p) => p.subjectType === 'User' && p.subjectKey.toLowerCase() === acc.email.toLowerCase());
        if (userPol) {
          await api.updateRbacPolicy(userPol.id, { ...userPol, isSuspended: false, suspendReason: '' });
        } else {
          await api.createRbacPolicy({
            subjectType: 'User',
            subjectKey: acc.email,
            displayName: `Mở khóa Chatbot — ${acc.fullName || acc.email}`,
            appScope: '*',
            allowedMethods: 'GET,POST',
            allowedApiPatterns: '/api/v1/*',
            deniedApiPatterns: '',
            dailyQuota: 200,
            requireConfirmForWrites: true,
            isSuspended: false,
            suspendReason: ''
          });
        }
        onToast?.(`Đã mở khóa quyền Chatbot cho ${acc.email}.`, 'success');
      } else {
        await api.suspendUser(acc.email, { reason: 'Quản trị viên tạm khóa quyền Chatbot từ bảng phân quyền' });
        onToast?.(`Đã tạm khóa quyền Chatbot của ${acc.email}.`, 'success');
      }
      await loadAll();
    } catch (err) {
      onToast?.(err.message || 'Không thể thay đổi trạng thái khóa Chatbot.', 'error');
    } finally {
      setBusy(false);
    }
  };

  const openPolicyCreate = () => {
    setEditingPolicyId(null);
    setPolicyForm(EMPTY_POLICY);
    setPolicyModalOpen(true);
  };

  const openPolicyEdit = (pol) => {
    setEditingPolicyId(pol.id);
    setPolicyForm({
      subjectType: pol.subjectType || 'Role',
      subjectKey: pol.subjectKey || '',
      displayName: pol.displayName || '',
      appScope: pol.appScope || '*',
      allowedMethods: pol.allowedMethods || 'GET',
      allowedApiPatterns: pol.allowedApiPatterns || '/api/v1/*',
      deniedApiPatterns: pol.deniedApiPatterns || '',
      dailyQuota: pol.dailyQuota ?? 200,
      requireConfirmForWrites: Boolean(pol.requireConfirmForWrites),
      isSuspended: Boolean(pol.isSuspended),
      suspendReason: pol.suspendReason || ''
    });
    setPolicyModalOpen(true);
  };

  const handleSavePolicy = async (e) => {
    e.preventDefault();
    if (!policyForm.subjectKey.trim() || !policyForm.displayName.trim()) {
      onToast?.('Vui lòng nhập Mã đối tượng và Tên quy tắc.', 'error');
      return;
    }
    setBusy(true);
    try {
      const payload = { ...policyForm, dailyQuota: Number(policyForm.dailyQuota) || 100 };
      if (editingPolicyId) {
        await api.updateRbacPolicy(editingPolicyId, payload);
        onToast?.('Đã cập nhật quy tắc phân quyền.', 'success');
      } else {
        await api.createRbacPolicy(payload);
        onToast?.('Đã tạo quy tắc phân quyền mới.', 'success');
      }
      setPolicyModalOpen(false);
      await loadAll();
    } catch (err) {
      onToast?.(err.message || 'Không thể lưu quy tắc phân quyền.', 'error');
    } finally {
      setBusy(false);
    }
  };

  const handleDeletePolicy = async (pol) => {
    if (!pol?.id || busy) return;
    if (!window.confirm(`Xóa quy tắc phân quyền "${pol.displayName}"?`)) return;
    setBusy(true);
    try {
      await api.deleteRbacPolicy(pol.id);
      onToast?.('Đã xóa quy tắc phân quyền.', 'success');
      setDrawerData(null);
      await loadAll();
    } catch (err) {
      onToast?.(err.message || 'Không thể xóa quy tắc.', 'error');
    } finally {
      setBusy(false);
    }
  };

  const handleEvaluate = async (e) => {
    e.preventDefault();
    setBusy(true);
    try {
      const roles = simForm.rolesText.split(',').map((s) => s.trim()).filter(Boolean);
      const res = await api.evaluateAccess({
        email: simForm.email.trim(),
        roles,
        appCode: simForm.appCode.trim(),
        httpMethod: simForm.httpMethod,
        routeTemplate: simForm.routeTemplate.trim()
      });
      setSimResult(res);
    } catch (err) {
      onToast?.(err.message || 'Không thể chạy kiểm thử phân quyền.', 'error');
    } finally {
      setBusy(false);
    }
  };

  const q = search.trim().toLowerCase();
  const filteredAccounts = q
    ? accounts.filter((a) => `${a.email} ${a.fullName} ${a.roles} ${a.status}`.toLowerCase().includes(q))
    : accounts;
  const filteredPolicies = q
    ? policies.filter((p) => `${p.subjectType} ${p.subjectKey} ${p.displayName} ${p.appScope} ${p.allowedApiPatterns}`.toLowerCase().includes(q))
    : policies;

  return (
    <div>
      <div className="ch-page-head">
        <div>
          <h1 className="ch-page-title">Phân quyền Tài khoản &amp; Chatbot</h1>
          <p className="ch-page-desc">
            Gán vai trò nhanh cho từng tài khoản, thiết lập ma trận quy tắc gọi API cho Chatbot và kiểm thử tức thì trước khi áp dụng.
          </p>
        </div>
        <div className="ch-head-actions">
          <button type="button" className="ch-btn" onClick={loadAll} disabled={loading}>
            <SyncIcon size={15} />
            <span>Làm mới</span>
          </button>
          <button type="button" className="ch-btn ch-btn-primary" onClick={openPolicyCreate}>
            <PlusIcon size={15} />
            <span>Thêm Quy tắc phân quyền</span>
          </button>
        </div>
      </div>

      {/* 3 Sub-tabs */}
      <div className="ch-tabs" role="tablist">
        <button type="button" role="tab" aria-selected={subTab === 'accounts'} className={`ch-tab ${subTab === 'accounts' ? 'active' : ''}`} onClick={() => setSubTab('accounts')}>
          Danh sách Tài khoản &amp; Phân quyền nhanh ({accounts.length})
        </button>
        <button type="button" role="tab" aria-selected={subTab === 'policies'} className={`ch-tab ${subTab === 'policies' ? 'active' : ''}`} onClick={() => setSubTab('policies')}>
          Ma trận Quy tắc phân quyền ({policies.length})
        </button>
        <button type="button" role="tab" aria-selected={subTab === 'simulator'} className={`ch-tab ${subTab === 'simulator' ? 'active' : ''}`} onClick={() => setSubTab('simulator')}>
          Kiểm thử phân quyền &amp; Lịch sử thay đổi ({history.length})
        </button>
      </div>

      {/* Sub-tab 1: Accounts */}
      {subTab === 'accounts' ? (
        <section className="ch-card">
          <div className="ch-toolbar">
            <div style={{ position: 'relative', flex: '1 1 280px', maxWidth: 420 }}>
              <span className="ch-sidebar-search-ico"><SearchIcon size={14} /></span>
              <input
                type="search"
                className="ch-input"
                style={{ width: '100%', paddingLeft: 32 }}
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                placeholder="Tìm theo email, họ tên hoặc vai trò..."
              />
            </div>
            <span className="ch-hint">Nhấp đúp vào bất kỳ tài khoản nào để xem chi tiết hành vi &amp; quyền hiện hành</span>
          </div>
          <div className="ch-table-wrap">
            {filteredAccounts.length === 0 ? (
              <div className="ch-empty">{loading ? 'Đang tải danh sách tài khoản...' : 'Không có tài khoản phù hợp.'}</div>
            ) : (
              <table className="ch-table" style={{ minWidth: 920 }}>
                <thead>
                  <tr>
                    <th>Tài khoản (Email)</th>
                    <th>Họ và tên</th>
                    <th>Vai trò hiện tại</th>
                    <th>Trạng thái</th>
                    <th>Điểm rủi ro</th>
                    <th>Gọi 24h / Bị chặn</th>
                    <th style={{ width: 250 }}>Thao tác nhanh</th>
                  </tr>
                </thead>
                <tbody>
                  {filteredAccounts.map((acc) => (
                    <tr
                      key={acc.email}
                      onDoubleClick={() => setDrawerData({ kind: 'account', item: acc })}
                    >
                      <td><span className="ch-code">{acc.email}</span></td>
                      <td style={{ fontWeight: 600 }}>{acc.fullName || '—'}</td>
                      <td>
                        <div style={{ display: 'flex', gap: 4, flexWrap: 'wrap' }}>
                          {String(acc.roles || 'Guest').split(',').map((r) => (
                            <span key={r} className="ch-badge ch-badge-green">{r.trim()}</span>
                          ))}
                        </div>
                      </td>
                      <td>
                        {acc.isChatbotSuspended ? (
                          <span className="ch-badge ch-badge-red">Đã khóa Chatbot</span>
                        ) : (
                          <span className="ch-badge ch-badge-green">{acc.status || 'Hoạt động'}</span>
                        )}
                      </td>
                      <td><RiskScoreBar score={acc.riskScore} /></td>
                      <td style={{ fontVariantNumeric: 'tabular-nums' }}>
                        <strong>{acc.calls24h ?? 0}</strong> lượt ·{' '}
                        <span style={{ color: (acc.denied24h || 0) > 0 ? '#dc2626' : '#64748b', fontWeight: 700 }}>
                          {acc.denied24h ?? 0} chặn
                        </span>
                      </td>
                      <td>
                        <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                          <button
                            type="button"
                            className="ch-btn ch-btn-xs ch-btn-soft"
                            onClick={(e) => { e.stopPropagation(); openAssignModal(acc); }}
                          >
                            Phân quyền / Gán vai trò
                          </button>
                          <button
                            type="button"
                            className={`ch-btn ch-btn-xs ${acc.isChatbotSuspended ? 'ch-btn-primary' : 'ch-btn-danger'}`}
                            disabled={busy}
                            onClick={(e) => { e.stopPropagation(); handleToggleAccountChatbot(acc); }}
                          >
                            <LockIcon size={12} />
                            <span>{acc.isChatbotSuspended ? 'Mở Chatbot' : 'Khóa Chatbot'}</span>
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
      ) : null}

      {/* Sub-tab 2: Policy Matrix */}
      {subTab === 'policies' ? (
        <section className="ch-card">
          <div className="ch-toolbar">
            <div style={{ position: 'relative', flex: '1 1 280px', maxWidth: 420 }}>
              <span className="ch-sidebar-search-ico"><SearchIcon size={14} /></span>
              <input
                type="search"
                className="ch-input"
                style={{ width: '100%', paddingLeft: 32 }}
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                placeholder="Tìm quy tắc theo vai trò, email, phạm vi ứng dụng..."
              />
            </div>
          </div>
          <div className="ch-table-wrap">
            {filteredPolicies.length === 0 ? (
              <div className="ch-empty">{loading ? 'Đang tải ma trận quy tắc...' : 'Chưa có quy tắc phân quyền nào.'}</div>
            ) : (
              <table className="ch-table" style={{ minWidth: 980 }}>
                <thead>
                  <tr>
                    <th>Loại &amp; Đối tượng</th>
                    <th>Tên quy tắc</th>
                    <th>Phạm vi App</th>
                    <th>Phương thức cho phép</th>
                    <th>Mẫu API cho phép / chặn</th>
                    <th>Hạn mức/ngày</th>
                    <th>Xác nhận ghi</th>
                    <th>Thao tác</th>
                  </tr>
                </thead>
                <tbody>
                  {filteredPolicies.map((p) => (
                    <tr key={p.id} onDoubleClick={() => setDrawerData({ kind: 'policy', item: p })}>
                      <td>
                        <span className={`ch-badge ${p.subjectType === 'User' ? 'ch-badge-blue' : 'ch-badge-green'}`}>
                          {p.subjectType === 'User' ? 'Tài khoản' : 'Vai trò'}
                        </span>
                        <div className="ch-code" style={{ marginTop: 4, display: 'inline-block' }}>{p.subjectKey}</div>
                      </td>
                      <td>
                        <div style={{ fontWeight: 700 }}>{p.displayName}</div>
                        {p.isSuspended ? <span className="ch-badge ch-badge-red" style={{ marginTop: 4 }}>Đang đình chỉ</span> : null}
                      </td>
                      <td><span className="ch-badge ch-badge-slate">{p.appScope || '*'}</span></td>
                      <td><span className="ch-code">{p.allowedMethods}</span></td>
                      <td>
                        <div style={{ fontSize: 12, color: '#00703c' }}>Cho phép: {p.allowedApiPatterns || '*'}</div>
                        {p.deniedApiPatterns ? <div style={{ fontSize: 12, color: '#dc2626' }}>Chặn: {p.deniedApiPatterns}</div> : null}
                      </td>
                      <td style={{ fontWeight: 700, fontVariantNumeric: 'tabular-nums' }}>{p.dailyQuota}</td>
                      <td>
                        {p.requireConfirmForWrites ? (
                          <span className="ch-badge ch-badge-green">Bắt buộc</span>
                        ) : (
                          <span className="ch-badge ch-badge-amber">Không</span>
                        )}
                      </td>
                      <td>
                        <div style={{ display: 'flex', gap: 6 }}>
                          <button type="button" className="ch-btn ch-btn-xs ch-btn-soft" onClick={(e) => { e.stopPropagation(); openPolicyEdit(p); }}>Sửa</button>
                          <button type="button" className="ch-btn ch-btn-xs ch-btn-danger" onClick={(e) => { e.stopPropagation(); handleDeletePolicy(p); }}>Xóa</button>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </div>
        </section>
      ) : null}

      {/* Sub-tab 3: Simulator & Immutable Change History */}
      {subTab === 'simulator' ? (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
          <section className="ch-card">
            <div className="ch-card-header">
              <h3 className="ch-card-title">
                <ShieldUsersIcon size={16} />
                <span>Trình Kiểm thử Phân quyền Tức thì</span>
              </h3>
            </div>
            <div className="ch-card-body">
              <form onSubmit={handleEvaluate} style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(180px, 1fr))', gap: 12, alignItems: 'end' }}>
                <div className="ch-field">
                  <label className="ch-label">Tài khoản kiểm thử</label>
                  <select
                    className="ch-select"
                    value={simForm.email}
                    onChange={(e) => {
                      const val = e.target.value;
                      const match = accounts.find((a) => a.email === val);
                      setSimForm((p) => ({ ...p, email: val, rolesText: match?.roles || p.rolesText }));
                    }}
                  >
                    <option value="">-- Chọn tài khoản kiểm thử --</option>
                    {accounts.map((a) => (
                      <option key={a.email} value={a.email}>
                        {a.fullName ? `${a.fullName} (${a.email})` : a.email}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="ch-field">
                  <label className="ch-label">Vai trò (phân cách dấu phẩy)</label>
                  <input
                    className="ch-input"
                    value={simForm.rolesText}
                    onChange={(e) => setSimForm((p) => ({ ...p, rolesText: e.target.value }))}
                  />
                </div>
                <div className="ch-field">
                  <label className="ch-label">Ứng dụng</label>
                  <select className="ch-select" value={simForm.appCode} onChange={(e) => setSimForm((p) => ({ ...p, appCode: e.target.value }))}>
                    {apps.map((a) => <option key={a.appCode} value={a.appCode}>{a.appCode}</option>)}
                    {apps.length === 0 ? <option value="MiniDMS">MiniDMS</option> : null}
                  </select>
                </div>
                <div className="ch-field">
                  <label className="ch-label">Phương thức</label>
                  <select className="ch-select" value={simForm.httpMethod} onChange={(e) => setSimForm((p) => ({ ...p, httpMethod: e.target.value }))}>
                    <option value="GET">GET</option>
                    <option value="POST">POST</option>
                    <option value="PUT">PUT</option>
                    <option value="DELETE">DELETE</option>
                  </select>
                </div>
                <div className="ch-field">
                  <label className="ch-label">Đường dẫn API</label>
                  <input
                    className="ch-input mono"
                    value={simForm.routeTemplate}
                    onChange={(e) => setSimForm((p) => ({ ...p, routeTemplate: e.target.value }))}
                  />
                </div>
                <button type="submit" className="ch-btn ch-btn-primary" disabled={busy}>
                  <CheckCircleIcon size={15} />
                  <span>{busy ? 'Đang kiểm tra...' : 'Kiểm thử quyền'}</span>
                </button>
              </form>

              {simResult ? (
                <div
                  style={{
                    marginTop: 14,
                    padding: '12px 16px',
                    borderRadius: 10,
                    border: `1px solid ${simResult.allowed ? '#a7f3d0' : '#fecaca'}`,
                    background: simResult.allowed ? '#ecfdf5' : '#fef2f2',
                    display: 'flex',
                    alignItems: 'center',
                    justifyContent: 'space-between',
                    gap: 12,
                    flexWrap: 'wrap'
                  }}
                >
                  <div>
                    <div style={{ fontWeight: 800, fontSize: 14.5, color: simResult.allowed ? '#00703c' : '#b91c1c' }}>
                      {simResult.allowed ? 'ĐƯỢC PHÉP TRUY CẬP (ALLOWED)' : 'BỊ TỪ CHỐI TRUY CẬP (DENIED)'}
                    </div>
                    <div style={{ fontSize: 13, color: '#334155', marginTop: 3 }}>{simResult.reason}</div>
                  </div>
                  <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                    <RiskBadge level={simResult.riskLevel} />
                    {simResult.requiresConfirmation ? <span className="ch-badge ch-badge-amber">Cần thẻ xác nhận</span> : null}
                  </div>
                </div>
              ) : null}
            </div>
          </section>

          <section className="ch-card">
            <div className="ch-card-header">
              <h3 className="ch-card-title">Lịch sử thay đổi Phân quyền (Không thể sửa xóa)</h3>
              <span className="ch-hint">Nhấp đúp dòng để xem dữ liệu Trước / Sau</span>
            </div>
            <div className="ch-table-wrap">
              {history.length === 0 ? (
                <div className="ch-empty">Chưa ghi nhận thay đổi phân quyền nào.</div>
              ) : (
                <table className="ch-table" style={{ minWidth: 820 }}>
                  <thead>
                    <tr>
                      <th>Thời điểm</th>
                      <th>Người thực hiện</th>
                      <th>Đối tượng tác động</th>
                      <th>Hành động</th>
                      <th>Lý do thay đổi</th>
                    </tr>
                  </thead>
                  <tbody>
                    {history.map((h) => (
                      <tr key={h.id} onDoubleClick={() => setDrawerData({ kind: 'history', item: h })}>
                        <td style={{ whiteSpace: 'nowrap', fontSize: 12, color: '#64748b' }}>{formatDateTime(h.createdAtUtc)}</td>
                        <td><span className="ch-code">{h.actorEmail}</span></td>
                        <td style={{ fontWeight: 600 }}>{h.targetSubject}</td>
                        <td><span className="ch-badge ch-badge-blue">{h.actionType}</span></td>
                        <td>{h.reason || '—'}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>
          </section>
        </div>
      ) : null}

      {/* Assign Role Modal */}
      <Modal
        open={Boolean(assignModal)}
        title={`Phân quyền nhanh — ${assignModal?.email || ''}`}
        onClose={() => setAssignModal(null)}
        width={520}
        footer={
          <>
            <button type="button" className="ch-btn" onClick={() => setAssignModal(null)}>Hủy</button>
            <button type="button" className="ch-btn ch-btn-primary" disabled={busy} onClick={handleAssignRole}>
              {busy ? 'Đang lưu...' : 'Lưu vai trò mới'}
            </button>
          </>
        }
      >
        <form onSubmit={handleAssignRole} style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
          <div className="ch-field">
            <label className="ch-label">Vai trò áp dụng (phân cách bởi dấu phẩy)</label>
            <input
              className="ch-input"
              value={assignForm.roles}
              onChange={(e) => setAssignForm((p) => ({ ...p, roles: e.target.value }))}
              placeholder="VD: Admin, Manager, Auditor, Staff"
            />
            <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap', marginTop: 4 }}>
              {['SuperAdmin', 'Admin', 'Manager', 'Auditor', 'Staff'].map((role) => (
                <button
                  key={role}
                  type="button"
                  className="ch-chip"
                  onClick={() => setAssignForm((p) => ({ ...p, roles: role }))}
                >
                  {role}
                </button>
              ))}
            </div>
          </div>
          <div className="ch-field">
            <label className="ch-label">Phạm vi Ứng dụng</label>
            <select
              className="ch-select"
              value={assignForm.appScope}
              onChange={(e) => setAssignForm((p) => ({ ...p, appScope: e.target.value }))}
            >
              <option value="*">Toàn bộ 39 ứng dụng (*)</option>
              {apps.map((a) => <option key={a.appCode} value={a.appCode}>{a.appCode} — {a.appName}</option>)}
            </select>
          </div>
          <div className="ch-field">
            <label className="ch-label">Lý do cập nhật (ghi vào lịch sử kiểm toán)</label>
            <textarea
              className="ch-textarea"
              rows={2}
              value={assignForm.reason}
              onChange={(e) => setAssignForm((p) => ({ ...p, reason: e.target.value }))}
            />
          </div>
        </form>
      </Modal>

      {/* Policy Create / Edit Modal */}
      <Modal
        open={policyModalOpen}
        title={editingPolicyId ? 'Chỉnh sửa Quy tắc phân quyền' : 'Thêm Quy tắc phân quyền mới'}
        onClose={() => setPolicyModalOpen(false)}
        width={620}
        footer={
          <>
            <button type="button" className="ch-btn" onClick={() => setPolicyModalOpen(false)}>Hủy</button>
            <button type="button" className="ch-btn ch-btn-primary" disabled={busy} onClick={handleSavePolicy}>
              {busy ? 'Đang lưu...' : 'Lưu quy tắc'}
            </button>
          </>
        }
      >
        <form onSubmit={handleSavePolicy} style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Loại đối tượng *</label>
              <select
                className="ch-select"
                value={policyForm.subjectType}
                onChange={(e) => setPolicyForm((p) => ({ ...p, subjectType: e.target.value }))}
              >
                <option value="Role">Theo Vai trò (Role)</option>
                <option value="User">Theo Tài khoản cụ thể (User)</option>
              </select>
            </div>
            <div className="ch-field">
              <label className="ch-label">Mã Vai trò hoặc Email *</label>
              <input
                className="ch-input"
                value={policyForm.subjectKey}
                onChange={(e) => setPolicyForm((p) => ({ ...p, subjectKey: e.target.value }))}
                placeholder={policyForm.subjectType === 'User' ? 'staff@vinacore.vn' : 'Manager'}
              />
            </div>
          </div>

          <div className="ch-field">
            <label className="ch-label">Tên mô tả quy tắc *</label>
            <input
              className="ch-input"
              value={policyForm.displayName}
              onChange={(e) => setPolicyForm((p) => ({ ...p, displayName: e.target.value }))}
              placeholder="VD: Quản lý được tra cứu & tạo phiếu trên MiniDMS"
            />
          </div>

          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Phạm vi Ứng dụng (appScope)</label>
              <input
                className="ch-input"
                value={policyForm.appScope}
                onChange={(e) => setPolicyForm((p) => ({ ...p, appScope: e.target.value }))}
                placeholder="* hoặc MiniDMS,MiniHR"
              />
            </div>
            <div className="ch-field">
              <label className="ch-label">Phương thức cho phép</label>
              <input
                className="ch-input mono"
                value={policyForm.allowedMethods}
                onChange={(e) => setPolicyForm((p) => ({ ...p, allowedMethods: e.target.value }))}
                placeholder="GET,POST,PUT"
              />
            </div>
          </div>

          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Mẫu đường dẫn được phép</label>
              <input
                className="ch-input mono"
                value={policyForm.allowedApiPatterns}
                onChange={(e) => setPolicyForm((p) => ({ ...p, allowedApiPatterns: e.target.value }))}
                placeholder="/api/v1/*"
              />
            </div>
            <div className="ch-field">
              <label className="ch-label">Mẫu đường dẫn bị chặn</label>
              <input
                className="ch-input mono"
                value={policyForm.deniedApiPatterns}
                onChange={(e) => setPolicyForm((p) => ({ ...p, deniedApiPatterns: e.target.value }))}
                placeholder="/api/v1/vault/*,/api/v1/rbac/*"
              />
            </div>
          </div>

          <div className="ch-form-grid-2">
            <div className="ch-field">
              <label className="ch-label">Hạn mức lệnh / ngày</label>
              <input
                type="number"
                className="ch-input"
                min={1}
                value={policyForm.dailyQuota}
                onChange={(e) => setPolicyForm((p) => ({ ...p, dailyQuota: e.target.value }))}
              />
            </div>
            <div className="ch-field" style={{ justifyContent: 'flex-end' }}>
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 8, fontSize: 13, cursor: 'pointer', minHeight: 36 }}>
                <input
                  type="checkbox"
                  checked={policyForm.requireConfirmForWrites}
                  onChange={(e) => setPolicyForm((p) => ({ ...p, requireConfirmForWrites: e.target.checked }))}
                />
                <span>Bắt buộc xác nhận cho lệnh ghi (POST/PUT/DELETE)</span>
              </label>
            </div>
          </div>
        </form>
      </Modal>

      {/* Right-hand Detail Drawer for any table row */}
      <DetailDrawer
        open={Boolean(drawerData)}
        title={
          drawerData?.kind === 'account'
            ? drawerData.item.fullName || drawerData.item.email
            : drawerData?.kind === 'policy'
              ? drawerData.item.displayName
              : drawerData?.kind === 'history'
                ? `Thay đổi quyền: ${drawerData.item.actionType}`
                : 'Chi tiết'
        }
        subtitle={
          drawerData?.kind === 'account'
            ? drawerData.item.email
            : drawerData?.kind === 'policy'
              ? `${drawerData.item.subjectType}: ${drawerData.item.subjectKey}`
              : drawerData?.kind === 'history'
                ? `${drawerData.item.actorEmail} · ${formatDateTime(drawerData.item.createdAtUtc)}`
                : ''
        }
        onClose={() => setDrawerData(null)}
      >
        {drawerData?.kind === 'account' ? (
          <div className="ch-kv-list">
            <div className="ch-kv-row"><span className="ch-kv-key">Email</span><span className="ch-kv-val">{drawerData.item.email}</span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Vai trò</span><span className="ch-kv-val">{drawerData.item.roles}</span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Đơn vị / Tenant</span><span className="ch-kv-val">{drawerData.item.tenantId || 'Mặc định'}</span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Trạng thái Chatbot</span><span className="ch-kv-val">{drawerData.item.isChatbotSuspended ? `Đang khóa (${drawerData.item.suspendReason || 'Quản trị khóa'})` : 'Đang hoạt động'}</span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Điểm rủi ro</span><span className="ch-kv-val"><RiskScoreBar score={drawerData.item.riskScore} /></span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Tổng lệnh 24h / Bị chặn</span><span className="ch-kv-val">{drawerData.item.calls24h} / {drawerData.item.denied24h}</span></div>
            <div className="ch-kv-row"><span className="ch-kv-key">Hoạt động gần nhất</span><span className="ch-kv-val">{formatDateTime(drawerData.item.lastActiveAtUtc)}</span></div>
          </div>
        ) : null}

        {drawerData?.kind === 'policy' ? (
          <>
            <div className="ch-kv-list">
              <div className="ch-kv-row"><span className="ch-kv-key">Đối tượng</span><span className="ch-kv-val">{drawerData.item.subjectType} · {drawerData.item.subjectKey}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Phạm vi ứng dụng</span><span className="ch-kv-val">{drawerData.item.appScope}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Phương thức</span><span className="ch-kv-val">{drawerData.item.allowedMethods}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">API cho phép</span><span className="ch-kv-val">{drawerData.item.allowedApiPatterns}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">API bị chặn</span><span className="ch-kv-val">{drawerData.item.deniedApiPatterns || 'Không có'}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Hạn mức ngày</span><span className="ch-kv-val">{drawerData.item.dailyQuota}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Cập nhật bởi</span><span className="ch-kv-val">{drawerData.item.updatedBy} · {formatDateTime(drawerData.item.updatedAtUtc)}</span></div>
            </div>
          </>
        ) : null}

        {drawerData?.kind === 'history' ? (
          <>
            <div className="ch-kv-list">
              <div className="ch-kv-row"><span className="ch-kv-key">Người thực hiện</span><span className="ch-kv-val">{drawerData.item.actorEmail}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Đối tượng</span><span className="ch-kv-val">{drawerData.item.targetSubject}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Lý do</span><span className="ch-kv-val">{drawerData.item.reason || '—'}</span></div>
            </div>
            <div>
              <div className="ch-label" style={{ marginBottom: 6 }}>Trạng thái trước khi thay đổi</div>
              <pre className="ch-pre">{prettyJson(drawerData.item.beforeJson)}</pre>
            </div>
            <div>
              <div className="ch-label" style={{ marginBottom: 6 }}>Trạng thái sau khi thay đổi</div>
              <pre className="ch-pre">{prettyJson(drawerData.item.afterJson)}</pre>
            </div>
          </>
        ) : null}
      </DetailDrawer>
    </div>
  );
}
