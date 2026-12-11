import React, { useCallback, useEffect, useState } from 'react';
import { api, toList } from '../api/client.js';
import {
  ActivityRadarIcon,
  AlertTriangleIcon,
  ApiBookIcon,
  BotConsoleIcon,
  DashboardIcon,
  KeyVaultIcon,
  ShieldUsersIcon,
  SparklesIcon,
  SyncIcon
} from '../components/Icons.jsx';
import { DetailDrawer, RiskScoreBar, SeverityBadge, formatDateTime } from '../components/DetailDrawer.jsx';

export function DashboardPage({ onNavigate, onToast, onSummaryLoaded }) {
  const [summary, setSummary] = useState(null);
  const [apps, setApps] = useState([]);
  const [loading, setLoading] = useState(true);
  const [selectedAlert, setSelectedAlert] = useState(null);
  const [busyId, setBusyId] = useState(null);

  const loadData = useCallback(async () => {
    setLoading(true);
    try {
      const [sumData, appsData] = await Promise.all([
        api.getDashboardSummary(),
        api.getRegistryApps().catch(() => [])
      ]);
      setSummary(sumData);
      setApps(toList(appsData));
      onSummaryLoaded?.(sumData);
    } catch (err) {
      onToast?.(err.message || 'Không tải được dữ liệu tổng quan.', 'error');
    } finally {
      setLoading(false);
    }
  }, [onToast, onSummaryLoaded]);

  useEffect(() => {
    loadData();
  }, [loadData]);

  const handleResolveAlert = async (alert) => {
    if (!alert?.id || busyId) return;
    setBusyId(alert.id);
    try {
      await api.resolveAlert(alert.id, { status: 'Resolved', note: 'Đã xác minh và xử lý từ màn hình Tổng quan' });
      onToast?.(`Đã đóng cảnh báo "${alert.title}".`, 'success');
      setSelectedAlert(null);
      await loadData();
    } catch (err) {
      onToast?.(err.message || 'Không thể đánh dấu xử lý cảnh báo.', 'error');
    } finally {
      setBusyId(null);
    }
  };

  const handleSuspendFromAlert = async (email) => {
    if (!email || busyId) return;
    setBusyId(email);
    try {
      await api.suspendUser(email, { reason: 'Tạm khóa quyền Chatbot do phát hiện cảnh báo rủi ro cao' });
      onToast?.(`Đã tạm khóa quyền Chatbot của tài khoản ${email}.`, 'success');
      setSelectedAlert(null);
      await loadData();
    } catch (err) {
      onToast?.(err.message || 'Không thể khóa quyền tài khoản.', 'error');
    } finally {
      setBusyId(null);
    }
  };

  const recentAlerts = toList(summary?.recentAlerts);
  const topAppsFromSummary = toList(summary?.topApps);
  const topAppCoverage = apps.length > 0
    ? [...apps].sort((a, b) => (b.endpointCount || 0) - (a.endpointCount || 0)).slice(0, 10)
    : topAppsFromSummary.slice(0, 10);

  const maxBar = Math.max(
    1,
    ...topAppCoverage.map((a) => (a.endpointCount ?? a.eventCount ?? 0))
  );

  const kpis = [
    {
      label: 'App kết nối',
      value: summary?.totalApps ?? apps.length ?? 39,
      sub: 'Ứng dụng trong hệ sinh thái',
      icon: <DashboardIcon size={16} />,
      onClick: () => onNavigate('registry')
    },
    {
      label: 'API đã trích dẫn',
      value: summary?.totalApis ?? 0,
      sub: 'Kèm mô tả tác dụng & schema',
      icon: <ApiBookIcon size={16} />,
      onClick: () => onNavigate('registry')
    },
    {
      label: 'Key / Token hoạt động',
      value: summary?.activeKeys ?? 0,
      sub: 'Mã hóa an toàn trong Kho Key',
      icon: <KeyVaultIcon size={16} />,
      onClick: () => onNavigate('vault')
    },
    {
      label: 'Quy tắc phân quyền',
      value: summary?.activePolicies ?? 0,
      sub: `${summary?.suspendedUsers ?? 0} tài khoản đang tạm khóa`,
      icon: <ShieldUsersIcon size={16} />,
      onClick: () => onNavigate('rbac')
    },
    {
      label: 'Hành vi 24 giờ',
      value: summary?.events24h ?? 0,
      sub: `${summary?.highRiskEvents24h ?? 0} lượt điểm rủi ro cao`,
      icon: <ActivityRadarIcon size={16} />,
      tone: (summary?.highRiskEvents24h || 0) > 0 ? 'warn' : undefined,
      onClick: () => onNavigate('monitor')
    },
    {
      label: 'Cảnh báo rủi ro mở',
      value: summary?.openAlerts ?? 0,
      sub: 'Cần quản trị viên kiểm tra',
      icon: <AlertTriangleIcon size={16} />,
      tone: (summary?.openAlerts || 0) > 0 ? 'danger' : undefined,
      onClick: () => onNavigate('monitor')
    }
  ];

  return (
    <div>
      <div className="ch-page-head">
        <div>
          <h1 className="ch-page-title">Tổng quan Trung tâm AI</h1>
          <p className="ch-page-desc">
            Giám sát hợp nhất 39 ứng dụng kết nối, kho API đã trích dẫn, kho khóa kết nối AI, phân quyền và cảnh báo an toàn theo thời gian thực.
          </p>
        </div>
        <div className="ch-head-actions">
          <button type="button" className="ch-btn" onClick={loadData} disabled={loading}>
            <SyncIcon size={15} />
            <span>{loading ? 'Đang tải...' : 'Làm mới dữ liệu'}</span>
          </button>
          <button type="button" className="ch-btn ch-btn-primary" onClick={() => onNavigate('console')}>
            <BotConsoleIcon size={15} />
            <span>Mở Bàn điều hành Chatbot</span>
          </button>
        </div>
      </div>

      {/* 6 KPI Cards */}
      <div className="ch-kpi-grid">
        {kpis.map((k) => (
          <div
            key={k.label}
            className="ch-kpi-card"
            role="button"
            tabIndex={0}
            style={{ cursor: 'pointer' }}
            onClick={k.onClick}
            onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') k.onClick(); }}
          >
            <div className="ch-kpi-top">
              <span className="ch-kpi-label">{k.label}</span>
              <span className={`ch-kpi-icon ${k.tone || ''}`}>{k.icon}</span>
            </div>
            <div className="ch-kpi-value">{loading && !summary ? '—' : k.value}</div>
            <div className="ch-kpi-sub">{k.sub}</div>
          </div>
        ))}
      </div>

      {/* Quick-Action Banner */}
      <div className="ch-banner">
        <div>
          <h2 className="ch-banner-title">Thử nghiệm Chatbot Phân quyền &amp; Giám sát ngay</h2>
          <p className="ch-banner-desc">
            Tra cứu tác dụng từng hàm API bằng tiếng Việt, kiểm tra tài khoản bị chặn 403 trong ngày hoặc gán vai trò mới với bước xác nhận an toàn trước khi lưu.
          </p>
        </div>
        <div className="ch-head-actions">
          <button type="button" className="ch-btn ch-btn-soft" onClick={() => onNavigate('registry')}>
            <ApiBookIcon size={15} />
            <span>Tra cứu Kho API</span>
          </button>
          <button type="button" className="ch-btn ch-btn-primary" onClick={() => onNavigate('console')}>
            <SparklesIcon size={15} />
            <span>Thử nghiệm Chatbot ngay</span>
          </button>
        </div>
      </div>

      {/* Open Alerts + Top Apps API Coverage */}
      <div className="ch-grid-2">
        <section className="ch-card">
          <div className="ch-card-header">
            <h3 className="ch-card-title">
              <AlertTriangleIcon size={16} />
              <span>Cảnh báo rủi ro đang mở ({recentAlerts.length})</span>
            </h3>
            <button type="button" className="ch-btn ch-btn-sm" onClick={() => onNavigate('monitor')}>
              Xem toàn bộ nhật ký
            </button>
          </div>
          <div className="ch-table-wrap">
            {recentAlerts.length === 0 ? (
              <div className="ch-empty">
                {loading ? 'Đang tải danh sách cảnh báo...' : 'Không có cảnh báo rủi ro nào đang mở. Hệ thống vận hành an toàn.'}
              </div>
            ) : (
              <table className="ch-table">
                <thead>
                  <tr>
                    <th>Mức độ</th>
                    <th>Cảnh báo &amp; Mã quy tắc</th>
                    <th>Tài khoản</th>
                    <th>Ứng dụng</th>
                    <th>Thời điểm</th>
                  </tr>
                </thead>
                <tbody>
                  {recentAlerts.map((a) => (
                    <tr
                      key={a.id}
                      onDoubleClick={() => setSelectedAlert(a)}
                      onClick={() => setSelectedAlert(a)}
                      title="Nhấn hoặc nhấp đúp để xem chi tiết và xử lý"
                    >
                      <td><SeverityBadge severity={a.severity} /></td>
                      <td>
                        <div style={{ fontWeight: 700, color: '#0f172a' }}>{a.title}</div>
                        <div className="ch-hint">{a.ruleCode}</div>
                      </td>
                      <td><span className="ch-code">{a.userEmail}</span></td>
                      <td><span className="ch-badge ch-badge-slate">{a.appCode || 'Toàn hệ thống'}</span></td>
                      <td style={{ whiteSpace: 'nowrap', color: '#64748b', fontSize: 12 }}>{formatDateTime(a.createdAtUtc)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </div>
        </section>

        <section className="ch-card">
          <div className="ch-card-header">
            <h3 className="ch-card-title">
              <ApiBookIcon size={16} />
              <span>Độ phủ API &amp; Mức sử dụng theo Ứng dụng</span>
            </h3>
            <button type="button" className="ch-btn ch-btn-sm" onClick={() => onNavigate('registry')}>
              Quản lý 39 App
            </button>
          </div>
          <div className="ch-card-body" style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
            {topAppCoverage.length === 0 ? (
              <div className="ch-empty">{loading ? 'Đang tải biểu đồ độ phủ...' : 'Chưa có dữ liệu thống kê ứng dụng.'}</div>
            ) : (
              topAppCoverage.map((item) => {
                const count = item.endpointCount ?? item.eventCount ?? 0;
                const pct = Math.max(6, Math.round((count / maxBar) * 100));
                return (
                  <div key={item.appCode} className="ch-bar-row">
                    <div style={{ fontWeight: 700, color: '#0f172a', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }} title={item.appName || item.appCode}>
                      {item.appCode}
                    </div>
                    <div className="ch-bar-track">
                      <div className="ch-bar-fill" style={{ width: `${pct}%` }} />
                    </div>
                    <div style={{ textAlign: 'right', fontWeight: 700, color: '#00703c', fontVariantNumeric: 'tabular-nums' }}>
                      {count}
                    </div>
                  </div>
                );
              })
            )}

            {topAppsFromSummary.length > 0 ? (
              <div style={{ marginTop: 8, paddingTop: 12, borderTop: '1px solid #e2e8f0' }}>
                <div style={{ fontSize: 12, fontWeight: 700, color: '#64748b', marginBottom: 8, textTransform: 'uppercase' }}>
                  Ứng dụng có lưu lượng hành vi cao nhất
                </div>
                <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
                  {topAppsFromSummary.slice(0, 5).map((s) => (
                    <div key={s.appCode} style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 10, fontSize: 12.5 }}>
                      <span style={{ fontWeight: 600, minWidth: 110 }}>{s.appCode}</span>
                      <span className="ch-hint">{s.eventCount} lượt · {s.blockedCount} bị chặn</span>
                      <div style={{ width: 110 }}>
                        <RiskScoreBar score={Math.round(s.avgRiskScore || 0)} />
                      </div>
                    </div>
                  ))}
                </div>
              </div>
            ) : null}
          </div>
        </section>
      </div>

      {/* Alert Detail Drawer */}
      <DetailDrawer
        open={Boolean(selectedAlert)}
        title={selectedAlert?.title || 'Chi tiết cảnh báo'}
        subtitle={selectedAlert ? `Mã quy tắc: ${selectedAlert.ruleCode} · Trạng thái: ${selectedAlert.status}` : ''}
        onClose={() => setSelectedAlert(null)}
        footer={
          selectedAlert ? (
            <>
              <button
                type="button"
                className="ch-btn ch-btn-danger"
                disabled={Boolean(busyId)}
                onClick={() => handleSuspendFromAlert(selectedAlert.userEmail)}
              >
                Khóa quyền Chatbot user này
              </button>
              <button
                type="button"
                className="ch-btn ch-btn-primary"
                disabled={Boolean(busyId)}
                onClick={() => handleResolveAlert(selectedAlert)}
              >
                Đánh dấu đã xử lý
              </button>
            </>
          ) : null
        }
      >
        {selectedAlert ? (
          <>
            <div className="ch-kv-list">
              <div className="ch-kv-row">
                <span className="ch-kv-key">Mức độ nghiêm trọng</span>
                <span className="ch-kv-val"><SeverityBadge severity={selectedAlert.severity} /></span>
              </div>
              <div className="ch-kv-row">
                <span className="ch-kv-key">Tài khoản liên quan</span>
                <span className="ch-kv-val"><span className="ch-code">{selectedAlert.userEmail}</span></span>
              </div>
              <div className="ch-kv-row">
                <span className="ch-kv-key">Ứng dụng phát sinh</span>
                <span className="ch-kv-val">{selectedAlert.appCode || 'Toàn hệ thống'}</span>
              </div>
              <div className="ch-kv-row">
                <span className="ch-kv-key">Thời điểm ghi nhận</span>
                <span className="ch-kv-val">{formatDateTime(selectedAlert.createdAtUtc)}</span>
              </div>
              <div className="ch-kv-row">
                <span className="ch-kv-key">Trạng thái xử lý</span>
                <span className="ch-kv-val">{selectedAlert.status}</span>
              </div>
            </div>
            <div>
              <div className="ch-label" style={{ marginBottom: 6 }}>Nội dung chi tiết cảnh báo</div>
              <pre className="ch-pre">{selectedAlert.detail}</pre>
            </div>
          </>
        ) : null}
      </DetailDrawer>
    </div>
  );
}
