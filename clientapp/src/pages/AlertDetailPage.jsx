import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { api, toList } from '../api/client.js';
import {
  ActivityRadarIcon,
  AlertTriangleIcon,
  CheckCircleIcon,
  LockIcon,
  ShieldUsersIcon
} from '../components/Icons.jsx';
import { OutcomeBadge, RiskScoreBar, SeverityBadge, formatDateTime } from '../components/DetailDrawer.jsx';

function matchesAppScope(scope, appCode) {
  if (!appCode) return true;
  const raw = String(scope || '*').trim();
  if (!raw || raw === '*') return true;
  const target = String(appCode).trim().toLowerCase();
  return raw.split(',').some((s) => {
    const item = s.trim().toLowerCase();
    return item === '*' || item === target;
  });
}

export function AlertDetailPage({ alertId, onNavigatePath, onToast }) {
  const [tab, setTab] = useState('overview');
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState('');

  const [alert, setAlert] = useState(null);
  const [userEvents, setUserEvents] = useState([]);
  const [accounts, setAccounts] = useState([]);
  const [policies, setPolicies] = useState([]);

  const [resolveNote, setResolveNote] = useState('Đã rà soát nhật ký prompt & xác minh phân quyền RBAC.');
  const [suspendReason, setSuspendReason] = useState('Tạm khóa quyền Chatbot do phát hiện hành vi bất thường mức cao.');

  const loadAll = useCallback(async () => {
    setLoading(true);
    try {
      const alertsRes = await api.getMonitorAlerts({});
      const list = toList(alertsRes);
      const found = list.find((a) => String(a.id) === String(alertId)) || null;
      setAlert(found);

      if (found?.userEmail) {
        const [evRes, accRes, polRes] = await Promise.all([
          api.getMonitorEvents({ email: found.userEmail, userEmail: found.userEmail }).catch(() => []),
          api.getRbacAccounts({ q: found.userEmail }).catch(() => []),
          api.getRbacPolicies(found.appCode ? { appCode: found.appCode } : {}).catch(() => [])
        ]);
        const evList = toList(evRes).filter(
          (e) => String(e.userEmail || '').toLowerCase() === String(found.userEmail).toLowerCase()
        );
        setUserEvents(evList);
        setAccounts(toList(accRes));
        setPolicies(toList(polRes).filter((p) => matchesAppScope(p.appScope, found.appCode)));
      }
    } catch (err) {
      onToast?.(err.message || 'Không tải được chi tiết cảnh báo.', 'error');
    } finally {
      setLoading(false);
    }
  }, [alertId, onToast]);

  useEffect(() => {
    loadAll();
  }, [loadAll]);

  const evidenceEvents = useMemo(() => {
    if (!alert) return [];
    const flagged = userEvents.filter(
      (ev) =>
        (Number(ev.riskScore) || 0) >= 40 ||
        String(ev.outcome || '').toLowerCase().includes('block') ||
        (alert.appCode && String(ev.appCode || '').toLowerCase() === String(alert.appCode).toLowerCase())
    );
    return flagged.length > 0 ? flagged : userEvents.slice(0, 10);
  }, [alert, userEvents]);

  const timeline24h = useMemo(() => {
    const cutoff = Date.now() - 24 * 3600 * 1000;
    const recent = userEvents.filter((e) => {
      const ts = new Date(e.createdAtUtc || 0).getTime();
      return Number.isNaN(ts) || ts >= cutoff;
    });
    return (recent.length > 0 ? recent : userEvents).slice().sort(
      (a, b) => new Date(b.createdAtUtc || 0).getTime() - new Date(a.createdAtUtc || 0).getTime()
    );
  }, [userEvents]);

  const matchedAccount = useMemo(() => {
    if (!alert?.userEmail) return null;
    return accounts.find((a) => String(a.email || a.userEmail || '').toLowerCase() === String(alert.userEmail).toLowerCase()) || null;
  }, [accounts, alert]);

  const handleResolve = async () => {
    if (!alert?.id || busy) return;
    setBusy('resolve');
    try {
      await api.resolveAlert(alert.id, { status: 'Resolved', note: resolveNote.trim() || 'Đã xử lý từ trang chi tiết cảnh báo' });
      onToast?.(`Đã đánh dấu xử lý cảnh báo "${alert.title}".`, 'success');
      await loadAll();
    } catch (err) {
      onToast?.(err.message || 'Không thể đánh dấu xử lý cảnh báo.', 'error');
    } finally {
      setBusy('');
    }
  };

  const handleSuspend = async () => {
    if (!alert?.userEmail || busy) return;
    if (!window.confirm(`Tạm khóa quyền Chatbot của tài khoản "${alert.userEmail}" ngay lập tức?`)) return;
    setBusy('suspend');
    try {
      await api.suspendUser(alert.userEmail, { reason: suspendReason.trim() || 'Tạm khóa từ màn hình Chi tiết Cảnh báo' });
      onToast?.(`Đã tạm khóa quyền Chatbot của ${alert.userEmail}.`, 'success');
      await loadAll();
    } catch (err) {
      onToast?.(err.message || 'Không thể tạm khóa tài khoản.', 'error');
    } finally {
      setBusy('');
    }
  };

  if (loading && !alert) {
    return <div className="ch-card" style={{ padding: 24 }}>Đang tải hồ sơ điều tra cảnh báo #{alertId}...</div>;
  }

  if (!alert) {
    return (
      <div className="ch-card" style={{ padding: 24 }}>
        <h2 style={{ marginTop: 0 }}>Không tìm thấy cảnh báo #{alertId}</h2>
        <button type="button" className="ch-btn ch-btn-primary" onClick={() => onNavigatePath('/monitor')}>
          ← Quay lại Giám sát Hành vi &amp; Cảnh báo
        </button>
      </div>
    );
  }

  const isResolved = String(alert.status || '').toLowerCase() === 'resolved';
  const blockedCount = timeline24h.filter((e) => String(e.outcome || '').toLowerCase().includes('block')).length;
  const maxRisk = timeline24h.reduce((m, e) => Math.max(m, Number(e.riskScore) || 0), 0);

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
      {/* Header */}
      <div className="ch-page-head" style={{ marginBottom: 0 }}>
        <div>
          <div style={{ fontSize: 12, color: '#64748b', marginBottom: 4 }}>
            <button
              type="button"
              onClick={() => onNavigatePath('/monitor')}
              style={{ background: 'none', border: 'none', padding: 0, color: 'var(--vc-brand)', fontWeight: 700, cursor: 'pointer' }}
            >
              Giám sát Hành vi &amp; Cảnh báo
            </button>{' '}
            / <span className="ch-code">ALERT #{alert.id}</span>
          </div>
          <div style={{ display: 'flex', alignItems: 'center', gap: 10, flexWrap: 'wrap' }}>
            <h1 className="ch-page-title" style={{ margin: 0 }}>{alert.title}</h1>
            <SeverityBadge severity={alert.severity} />
            <span className="ch-code">{alert.ruleCode}</span>
            <span className={`ch-badge ${isResolved ? 'ch-badge-green' : 'ch-badge-amber'}`}>
              {isResolved ? 'Đã xử lý (Resolved)' : 'Đang mở (Open)'}
            </span>
          </div>
          <p className="ch-page-desc" style={{ marginTop: 4 }}>
            Tài khoản: <strong>{alert.userEmail}</strong> · Ứng dụng: <strong>{alert.appCode || 'Toàn hệ thống'}</strong> · Phát hiện lúc {formatDateTime(alert.createdAtUtc)}
          </p>
        </div>
        <div className="ch-head-actions">
          <button type="button" className="ch-btn" onClick={() => onNavigatePath('/monitor')}>
            ← Danh sách Cảnh báo
          </button>
          {!isResolved && (
            <button type="button" className="ch-btn ch-btn-primary" disabled={Boolean(busy)} onClick={handleResolve}>
              <CheckCircleIcon size={14} />
              <span>{busy === 'resolve' ? 'Đang xử lý...' : 'Đánh dấu đã xử lý'}</span>
            </button>
          )}
          <button type="button" className="ch-btn ch-btn-danger" disabled={Boolean(busy)} onClick={handleSuspend}>
            <LockIcon size={14} />
            <span>{busy === 'suspend' ? 'Đang khóa...' : 'Khóa quyền Chatbot'}</span>
          </button>
        </div>
      </div>

      {/* KPI Summary */}
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(190px, 1fr))', gap: 12 }}>
        <div className="ch-card" style={{ padding: '14px 16px' }}>
          <div className="ch-hint">Bằng chứng Prompt &amp; API</div>
          <div style={{ fontSize: 24, fontWeight: 800, marginTop: 4 }}>{evidenceEvents.length}</div>
          <div className="ch-hint">Sự kiện rủi ro / trùng ngữ cảnh</div>
        </div>
        <div className="ch-card" style={{ padding: '14px 16px' }}>
          <div className="ch-hint">Hành vi 24h của user</div>
          <div style={{ fontSize: 24, fontWeight: 800, marginTop: 4 }}>{timeline24h.length}</div>
          <div className="ch-hint">{blockedCount} lượt bị chặn (403 / Guard)</div>
        </div>
        <div className="ch-card" style={{ padding: '14px 16px' }}>
          <div className="ch-hint">Điểm rủi ro đỉnh (24h)</div>
          <div style={{ fontSize: 24, fontWeight: 800, marginTop: 4, color: maxRisk >= 75 ? '#dc2626' : '#ea580c' }}>
            {maxRisk} / 100
          </div>
          <div className="ch-hint">Thang đo hành vi bất thường</div>
        </div>
        <div className="ch-card" style={{ padding: '14px 16px' }}>
          <div className="ch-hint">Chính sách RBAC liên quan</div>
          <div style={{ fontSize: 24, fontWeight: 800, marginTop: 4 }}>{policies.length}</div>
          <div className="ch-hint">App: {alert.appCode || 'Tất cả'}</div>
        </div>
      </div>

      {/* 4 Tabs */}
      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
        <button type="button" className={`ch-btn ${tab === 'overview' ? 'ch-btn-primary' : 'ch-btn-soft'}`} onClick={() => setTab('overview')}>
          <AlertTriangleIcon size={15} />
          <span>1. Tổng quan cảnh báo</span>
        </button>
        <button type="button" className={`ch-btn ${tab === 'evidence' ? 'ch-btn-primary' : 'ch-btn-soft'}`} onClick={() => setTab('evidence')}>
          <ActivityRadarIcon size={15} />
          <span>2. Prompt &amp; API Evidence ({evidenceEvents.length})</span>
        </button>
        <button type="button" className={`ch-btn ${tab === 'timeline' ? 'ch-btn-primary' : 'ch-btn-soft'}`} onClick={() => setTab('timeline')}>
          <span>3. Timeline hành vi 24h của user ({timeline24h.length})</span>
        </button>
        <button type="button" className={`ch-btn ${tab === 'rbac' ? 'ch-btn-primary' : 'ch-btn-soft'}`} onClick={() => setTab('rbac')}>
          <ShieldUsersIcon size={15} />
          <span>4. Quyền RBAC &amp; Suspend/Resolve</span>
        </button>
      </div>

      {/* TAB 1: Overview */}
      {tab === 'overview' && (
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(320px, 1fr))', gap: 16 }}>
          <section className="ch-card" style={{ padding: 18 }}>
            <h3 className="ch-card-title" style={{ marginBottom: 12 }}>Thông tin Sự cố Cảnh báo</h3>
            <div className="ch-kv-list">
              <div className="ch-kv-row"><span className="ch-kv-key">Mã Cảnh báo</span><span className="ch-kv-val mono">#{alert.id}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Mức độ nghiêm trọng</span><span className="ch-kv-val"><SeverityBadge severity={alert.severity} /></span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Mã quy tắc phát hiện</span><span className="ch-kv-val mono">{alert.ruleCode}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Tài khoản liên quan</span><span className="ch-kv-val mono">{alert.userEmail}</span></div>
              <div className="ch-kv-row">
                <span className="ch-kv-key">Ứng dụng đích</span>
                <span className="ch-kv-val">
                  {alert.appCode ? (
                    <button type="button" className="ch-btn ch-btn-xs ch-btn-soft" onClick={() => onNavigatePath(`/registry/${encodeURIComponent(alert.appCode)}`)}>
                      Mở Kho API {alert.appCode} →
                    </button>
                  ) : 'Toàn hệ thống'}
                </span>
              </div>
              <div className="ch-kv-row"><span className="ch-kv-key">Trạng thái xử lý</span><span className="ch-kv-val">{alert.status}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Thời điểm phát hiện</span><span className="ch-kv-val">{formatDateTime(alert.createdAtUtc)}</span></div>
              {alert.resolvedBy ? (
                <div className="ch-kv-row"><span className="ch-kv-key">Người xử lý</span><span className="ch-kv-val">{alert.resolvedBy} · {formatDateTime(alert.resolvedAtUtc)}</span></div>
              ) : null}
            </div>
          </section>

          <section className="ch-card" style={{ padding: 18 }}>
            <h3 className="ch-card-title" style={{ marginBottom: 12 }}>Phân tích Chi tiết &amp; Khuyến nghị</h3>
            <pre className="ch-pre" style={{ whiteSpace: 'pre-wrap', minHeight: 160 }}>{alert.detail || 'Không có mô tả chi tiết bổ sung.'}</pre>
            <div style={{ marginTop: 12, padding: 12, borderRadius: 8, background: '#fffbeb', border: '1px solid #fde68a', fontSize: 12.5, color: '#92400e' }}>
              <strong>Quy trình SOC AI:</strong> Kiểm tra bằng chứng Prompt &amp; API ở Tab 2, đối chiếu chuỗi hành vi 24h ở Tab 3, sau đó khóa tạm quyền Chatbot hoặc đóng cảnh báo ở Tab 4.
            </div>
          </section>
        </div>
      )}

      {/* TAB 2: Prompt & API Evidence */}
      {tab === 'evidence' && (
        <div style={{ display: 'grid', gap: 12 }}>
          {evidenceEvents.map((ev) => (
            <section key={ev.id} className="ch-card" style={{ padding: 16 }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 10, flexWrap: 'wrap', marginBottom: 10 }}>
                <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                  <span className={`ch-method ch-method-${String(ev.httpMethod || 'GET').toUpperCase()}`}>{ev.httpMethod || 'GET'}</span>
                  <span className="ch-code">{ev.targetApi || '—'}</span>
                  <span className="ch-badge ch-badge-slate">{ev.appCode}</span>
                  <OutcomeBadge outcome={ev.outcome} />
                  {ev.anomalyTag ? <span className="ch-badge ch-badge-red">{ev.anomalyTag}</span> : null}
                </div>
                <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
                  <div style={{ width: 120 }}><RiskScoreBar score={ev.riskScore} /></div>
                  <span className="ch-hint">{formatDateTime(ev.createdAtUtc)}</span>
                </div>
              </div>
              <div className="ch-label" style={{ marginBottom: 6 }}>Toàn văn câu lệnh người dùng (Prompt Evidence)</div>
              <pre className="ch-pre" style={{ whiteSpace: 'pre-wrap' }}>{ev.promptText}</pre>
              <div style={{ display: 'flex', gap: 18, marginTop: 8, fontSize: 12, color: '#64748b', flexWrap: 'wrap' }}>
                <span>IP: <strong className="mono">{ev.ipAddress || '—'}</strong></span>
                <span>Vai trò: <strong>{ev.userRoles || '—'}</strong></span>
                <span>Độ trễ: <strong>{ev.latencyMs ?? 0} ms</strong></span>
                <span>Tenant: <strong>{ev.tenantId || 'Mặc định'}</strong></span>
              </div>
            </section>
          ))}
          {evidenceEvents.length === 0 && (
            <div className="ch-card ch-empty">Chưa có bản ghi Prompt &amp; API Evidence khớp với cảnh báo này.</div>
          )}
        </div>
      )}

      {/* TAB 3: 24h User Behavior Timeline */}
      {tab === 'timeline' && (
        <section className="ch-card">
          <div className="ch-card-header">
            <h3 className="ch-card-title">Dòng thời gian hành vi 24 giờ gần nhất — {alert.userEmail}</h3>
            <span className="ch-hint">{timeline24h.length} lượt tương tác · {blockedCount} lượt bị chặn</span>
          </div>
          <div className="ch-table-wrap" data-no-row-detail="true">
            <table className="ch-table" style={{ minWidth: 960 }}>
              <thead>
                <tr>
                  <th>Thời điểm</th>
                  <th>Ứng dụng</th>
                  <th>Câu lệnh (Prompt)</th>
                  <th>API đích</th>
                  <th>Kết quả</th>
                  <th>Điểm rủi ro</th>
                  <th>IP / Độ trễ</th>
                </tr>
              </thead>
              <tbody>
                {timeline24h.map((ev) => (
                  <tr key={ev.id}>
                    <td style={{ whiteSpace: 'nowrap', fontSize: 12 }}>{formatDateTime(ev.createdAtUtc)}</td>
                    <td><span className="ch-badge ch-badge-slate">{ev.appCode}</span></td>
                    <td style={{ maxWidth: 320, whiteSpace: 'normal' }}>
                      {ev.promptText}
                      {ev.anomalyTag ? <div><span className="ch-badge ch-badge-red" style={{ marginTop: 3 }}>{ev.anomalyTag}</span></div> : null}
                    </td>
                    <td>
                      <span className={`ch-method ch-method-${String(ev.httpMethod || 'GET').toUpperCase()}`} style={{ fontSize: 10, marginRight: 6 }}>
                        {ev.httpMethod || 'GET'}
                      </span>
                      <span className="ch-code" style={{ fontSize: 11.5 }}>{ev.targetApi || '—'}</span>
                    </td>
                    <td><OutcomeBadge outcome={ev.outcome} /></td>
                    <td><RiskScoreBar score={ev.riskScore} /></td>
                    <td style={{ fontSize: 12, whiteSpace: 'nowrap' }}>
                      <div className="mono">{ev.ipAddress || '—'}</div>
                      <div className="ch-hint">{ev.latencyMs ?? 0} ms</div>
                    </td>
                  </tr>
                ))}
                {timeline24h.length === 0 && (
                  <tr><td colSpan={7} className="ch-empty">Không có sự kiện hành vi nào trong 24h gần nhất.</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </section>
      )}

      {/* TAB 4: RBAC Permissions & Suspend/Resolve Actions */}
      {tab === 'rbac' && (
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(340px, 1fr))', gap: 16 }}>
          <section className="ch-card" style={{ padding: 18 }}>
            <h3 className="ch-card-title" style={{ marginBottom: 12 }}>Quyền RBAC hiện tại của {alert.userEmail}</h3>
            {matchedAccount ? (
              <div className="ch-kv-list" style={{ marginBottom: 14 }}>
                <div className="ch-kv-row"><span className="ch-kv-key">Email</span><span className="ch-kv-val mono">{matchedAccount.email || matchedAccount.userEmail}</span></div>
                <div className="ch-kv-row"><span className="ch-kv-key">Họ tên</span><span className="ch-kv-val">{matchedAccount.fullName || '—'}</span></div>
                <div className="ch-kv-row"><span className="ch-kv-key">Vai trò Chatbot</span><span className="ch-kv-val">{matchedAccount.roles || matchedAccount.roleName || '—'}</span></div>
                <div className="ch-kv-row"><span className="ch-kv-key">Trạng thái</span><span className="ch-kv-val">{matchedAccount.isChatbotSuspended ? <span className="ch-badge ch-badge-red">Đã tạm khóa</span> : <span className="ch-badge ch-badge-green">Đang hoạt động</span>}</span></div>
              </div>
            ) : (
              <div className="ch-hint" style={{ marginBottom: 14 }}>Tài khoản chưa có cấu hình ghi đè riêng; áp dụng vai trò chuẩn từ MiniSSO.</div>
            )}

            <div className="ch-label" style={{ marginBottom: 6 }}>Chính sách RBAC liên quan ({policies.length})</div>
            <div className="ch-table-wrap" data-no-row-detail="true">
              <table className="ch-table">
                <thead>
                  <tr><th>Vai trò</th><th>Pattern</th><th>Hiệu lực</th></tr>
                </thead>
                <tbody>
                  {policies.slice(0, 10).map((p) => {
                    const isDenyOnly = Boolean(p.deniedApiPatterns && !p.allowedApiPatterns);
                    return (
                      <tr key={p.id}>
                        <td><strong>{p.subjectKey || '—'}</strong></td>
                        <td className="mono">
                          {p.allowedApiPatterns ? <div style={{ fontSize: 12, color: '#00703c' }}>Cho phép: {p.allowedApiPatterns}</div> : null}
                          {p.deniedApiPatterns ? <div style={{ fontSize: 12, color: '#dc2626' }}>Chặn: {p.deniedApiPatterns}</div> : null}
                          {!p.allowedApiPatterns && !p.deniedApiPatterns ? '*' : null}
                        </td>
                        <td>
                          <span className={`ch-badge ${p.isSuspended || isDenyOnly ? 'ch-badge-red' : 'ch-badge-green'}`}>
                            {p.isSuspended ? 'Đình chỉ' : isDenyOnly ? 'Deny' : 'Allow'}
                          </span>
                        </td>
                      </tr>
                    );
                  })}
                  {policies.length === 0 && (
                    <tr><td colSpan={3} className="ch-empty">Chưa có chính sách RBAC riêng.</td></tr>
                  )}
                </tbody>
              </table>
            </div>
          </section>

          <section className="ch-card" style={{ padding: 18, display: 'grid', gap: 16, alignContent: 'start' }}>
            <div>
              <h3 className="ch-card-title" style={{ marginBottom: 8 }}>1. Đóng Cảnh báo (Resolve Alert)</h3>
              <textarea
                className="ch-textarea"
                rows={3}
                value={resolveNote}
                onChange={(e) => setResolveNote(e.target.value)}
                placeholder="Ghi chú kết luận kiểm tra của quản trị viên..."
              />
              <div style={{ marginTop: 10 }}>
                <button type="button" className="ch-btn ch-btn-primary" disabled={isResolved || Boolean(busy)} onClick={handleResolve}>
                  <CheckCircleIcon size={14} />
                  <span>{isResolved ? 'Cảnh báo đã được đóng' : busy === 'resolve' ? 'Đang lưu...' : 'Xác nhận Đã xử lý cảnh báo'}</span>
                </button>
              </div>
            </div>

            <div style={{ borderTop: '1px solid #e2e8f0', paddingTop: 14 }}>
              <h3 className="ch-card-title" style={{ marginBottom: 8, color: '#dc2626' }}>2. Khóa khẩn cấp quyền Chatbot (Suspend User)</h3>
              <textarea
                className="ch-textarea"
                rows={3}
                value={suspendReason}
                onChange={(e) => setSuspendReason(e.target.value)}
                placeholder="Lý do tạm khóa quyền sử dụng Chatbot của tài khoản..."
              />
              <div style={{ marginTop: 10 }}>
                <button type="button" className="ch-btn ch-btn-danger" disabled={Boolean(busy)} onClick={handleSuspend}>
                  <LockIcon size={14} />
                  <span>{busy === 'suspend' ? 'Đang khóa...' : `Khóa quyền Chatbot của ${alert.userEmail}`}</span>
                </button>
              </div>
            </div>
          </section>
        </div>
      )}
    </div>
  );
}
