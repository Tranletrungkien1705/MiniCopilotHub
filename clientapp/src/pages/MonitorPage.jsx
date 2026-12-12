import React, { useCallback, useEffect, useState } from 'react';
import { api, toList } from '../api/client.js';
import { openVinaPdfPreview } from '../vinacore-ui/index.js';
import {
  ActivityRadarIcon,
  AlertTriangleIcon,
  CheckCircleIcon,
  FileExcelIcon,
  FilePdfIcon,
  LockIcon,
  SearchIcon,
  SyncIcon
} from '../components/Icons.jsx';
import { DetailDrawer, OutcomeBadge, RiskScoreBar, SeverityBadge, formatDateTime } from '../components/DetailDrawer.jsx';

export function MonitorPage({ onToast, onNavigatePath }) {
  const [alerts, setAlerts] = useState([]);
  const [events, setEvents] = useState([]);
  const [apps, setApps] = useState([]);
  const [loading, setLoading] = useState(true);
  const [exporting, setExporting] = useState('');
  const [busyId, setBusyId] = useState('');

  // Event Filters
  const [emailFilter, setEmailFilter] = useState('');
  const [appFilter, setAppFilter] = useState('');
  const [outcomeFilter, setOutcomeFilter] = useState('');
  const [minRisk, setMinRisk] = useState('');
  const [alertStatusFilter, setAlertStatusFilter] = useState('Open');

  // Right-hand Detail Drawer (event or alert)
  const [drawerData, setDrawerData] = useState(null);

  const buildEventParams = useCallback(() => {
    const p = {};
    if (emailFilter.trim()) {
      p.email = emailFilter.trim();
      p.userEmail = emailFilter.trim();
    }
    if (appFilter) p.appCode = appFilter;
    if (outcomeFilter) p.outcome = outcomeFilter;
    if (minRisk !== '' && Number(minRisk) > 0) {
      p.minRisk = Number(minRisk);
      p.minRiskScore = Number(minRisk);
    }
    return p;
  }, [emailFilter, appFilter, outcomeFilter, minRisk]);

  const loadData = useCallback(async () => {
    setLoading(true);
    try {
      const [alertRes, eventRes, appRes] = await Promise.all([
        api.getMonitorAlerts(alertStatusFilter ? { status: alertStatusFilter } : {}),
        api.getMonitorEvents(buildEventParams()),
        api.getRegistryApps().catch(() => [])
      ]);
      setAlerts(toList(alertRes));
      setEvents(toList(eventRes));
      setApps(toList(appRes));
    } catch (err) {
      onToast?.(err.message || 'Không tải được dữ liệu giám sát hành vi.', 'error');
    } finally {
      setLoading(false);
    }
  }, [alertStatusFilter, buildEventParams, onToast]);

  useEffect(() => {
    const t = setTimeout(() => { loadData(); }, 120);
    return () => clearTimeout(t);
  }, [loadData]);

  const handleResolveAlert = async (alert) => {
    if (!alert?.id || busyId) return;
    setBusyId(`resolve-${alert.id}`);
    try {
      await api.resolveAlert(alert.id, { status: 'Resolved', note: 'Quản trị viên đã kiểm tra và đánh dấu xử lý' });
      onToast?.(`Đã đánh dấu xử lý cảnh báo "${alert.title}".`, 'success');
      setDrawerData(null);
      await loadData();
    } catch (err) {
      onToast?.(err.message || 'Không thể đánh dấu xử lý cảnh báo.', 'error');
    } finally {
      setBusyId('');
    }
  };

  const handleSuspendUser = async (email) => {
    if (!email || busyId) return;
    if (!window.confirm(`Tạm khóa quyền sử dụng Chatbot của tài khoản "${email}" ngay lập tức?`)) return;
    setBusyId(`suspend-${email}`);
    try {
      await api.suspendUser(email, { reason: 'Tạm khóa quyền Chatbot do hành vi bất thường từ màn hình Giám sát' });
      onToast?.(`Đã tạm khóa quyền Chatbot của tài khoản ${email}.`, 'success');
      setDrawerData(null);
      await loadData();
    } catch (err) {
      onToast?.(err.message || 'Không thể khóa quyền tài khoản.', 'error');
    } finally {
      setBusyId('');
    }
  };

  const handlePreviewPdf = async () => {
    if (exporting) return;
    setExporting('pdf');
    try {
      const blob = await api.fetchMonitorPdfBlob(buildEventParams());
      const fileName = `MiniCopilotHub-BaoCaoGiamSat-${new Date().toISOString().slice(0, 10)}.pdf`;
      openVinaPdfPreview(blob, 'Báo cáo Giám sát Hành vi & Cảnh báo AI', fileName);
    } catch (err) {
      onToast?.(err.message || 'Không thể xem trước báo cáo PDF.', 'error');
    } finally {
      setExporting('');
    }
  };

  const handleExportXlsx = async () => {
    if (exporting) return;
    setExporting('xlsx');
    try {
      await api.downloadMonitorXlsx(buildEventParams());
      onToast?.('Đã tải xuống báo cáo Excel (.xlsx).', 'success');
    } catch (err) {
      onToast?.(err.message || 'Không thể xuất file Excel.', 'error');
    } finally {
      setExporting('');
    }
  };

  // Client-side backup filter in case backend ignores optional query params
  const visibleEvents = events.filter((ev) => {
    if (emailFilter.trim() && !String(ev.userEmail || '').toLowerCase().includes(emailFilter.trim().toLowerCase())) return false;
    if (appFilter && ev.appCode !== appFilter) return false;
    if (outcomeFilter && String(ev.outcome || '').toLowerCase() !== outcomeFilter.toLowerCase()) return false;
    if (minRisk !== '' && (Number(ev.riskScore) || 0) < Number(minRisk)) return false;
    return true;
  });

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
      <div className="ch-page-head" style={{ marginBottom: 2 }}>
        <div>
          <h1 className="ch-page-title">Giám sát Hành vi &amp; Cảnh báo</h1>
          <p className="ch-page-desc">
            Theo dõi trực tiếp mọi lượt gọi Chatbot, phát hiện hành vi dò quyền 403 hoặc vi phạm an toàn và xử lý nhanh ngay trên màn hình.
          </p>
        </div>
        <div className="ch-head-actions">
          <button type="button" className="ch-btn" onClick={loadData} disabled={loading}>
            <SyncIcon size={15} />
            <span>Làm mới</span>
          </button>
          <button type="button" className="ch-btn ch-btn-soft" disabled={Boolean(exporting)} onClick={handlePreviewPdf}>
            <FilePdfIcon size={15} />
            <span>{exporting === 'pdf' ? 'Đang tạo PDF...' : 'Xem trước & In PDF'}</span>
          </button>
          <button type="button" className="ch-btn ch-btn-primary" disabled={Boolean(exporting)} onClick={handleExportXlsx}>
            <FileExcelIcon size={15} />
            <span>{exporting === 'xlsx' ? 'Đang xuất Excel...' : 'Xuất Excel (.xlsx)'}</span>
          </button>
        </div>
      </div>

      {/* Anomaly Alerts Card */}
      <section className="ch-card">
        <div className="ch-card-header">
          <h3 className="ch-card-title">
            <AlertTriangleIcon size={16} />
            <span>Cảnh báo bất thường ({alerts.length})</span>
          </h3>
          <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
            <select className="ch-select" style={{ minHeight: 32, padding: '4px 10px' }} value={alertStatusFilter} onChange={(e) => setAlertStatusFilter(e.target.value)}>
              <option value="Open">Đang mở (Open)</option>
              <option value="Resolved">Đã xử lý (Resolved)</option>
              <option value="">Tất cả trạng thái</option>
            </select>
          </div>
        </div>
        <div className="ch-table-wrap" data-no-row-detail="true">
          {alerts.length === 0 ? (
            <div className="ch-empty">
              {loading ? 'Đang tải danh sách cảnh báo...' : 'Không có cảnh báo bất thường nào trong bộ lọc này.'}
            </div>
          ) : (
            <table className="ch-table" style={{ minWidth: 980 }}>
              <thead>
                <tr>
                  <th style={{ width: 105 }}>Mức độ</th>
                  <th style={{ width: 195 }}>Mã quy tắc</th>
                  <th style={{ width: 185 }}>Tài khoản</th>
                  <th>Tiêu đề &amp; Chi tiết cảnh báo</th>
                  <th style={{ width: 140 }}>Thời điểm</th>
                  <th style={{ width: 320 }}>Hành động xử lý</th>
                </tr>
              </thead>
              <tbody>
                {alerts.map((a) => (
                  <tr
                    key={a.id}
                    style={{ cursor: 'pointer' }}
                    onClick={() => onNavigatePath?.(`/monitor/alerts/${encodeURIComponent(a.id)}`)}
                    title="Nhấn để mở trang điều tra chi tiết cảnh báo"
                  >
                    <td><SeverityBadge severity={a.severity} /></td>
                    <td><span className="ch-code">{a.ruleCode}</span></td>
                    <td>
                      <div className="ch-code" style={{ display: 'inline-block' }}>{a.userEmail}</div>
                      {a.appCode ? <div className="ch-hint" style={{ marginTop: 2 }}>{a.appCode}</div> : null}
                    </td>
                    <td>
                      <div style={{ fontWeight: 700, color: '#0f172a' }}>{a.title}</div>
                      <div className="ch-hint" style={{ marginTop: 2 }}>{a.detail}</div>
                    </td>
                    <td style={{ whiteSpace: 'nowrap', fontSize: 12, color: '#64748b' }}>{formatDateTime(a.createdAtUtc)}</td>
                    <td onClick={(e) => e.stopPropagation()}>
                      <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                        <button
                          type="button"
                          className="ch-btn ch-btn-xs ch-btn-primary"
                          onClick={() => onNavigatePath?.(`/monitor/alerts/${encodeURIComponent(a.id)}`)}
                        >
                          Điều tra 4-Tab
                        </button>
                        {String(a.status).toLowerCase() !== 'resolved' ? (
                          <button
                            type="button"
                            className="ch-btn ch-btn-xs ch-btn-soft"
                            disabled={Boolean(busyId)}
                            onClick={(e) => { e.stopPropagation(); handleResolveAlert(a); }}
                          >
                            <CheckCircleIcon size={12} />
                            <span>Đã xử lý</span>
                          </button>
                        ) : (
                          <span className="ch-badge ch-badge-green">Đã xử lý</span>
                        )}
                        <button
                          type="button"
                          className="ch-btn ch-btn-xs ch-btn-danger"
                          disabled={Boolean(busyId)}
                          onClick={(e) => { e.stopPropagation(); handleSuspendUser(a.userEmail); }}
                        >
                          <LockIcon size={12} />
                          <span>Khóa Chatbot</span>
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

      {/* Behavior Stream Card */}
      <section className="ch-card">
        <div className="ch-card-header">
          <h3 className="ch-card-title">
            <ActivityRadarIcon size={16} />
            <span>Nhật ký Hành vi Người dùng ({visibleEvents.length})</span>
          </h3>
          <span className="ch-hint">Nhấp đúp dòng để xem toàn bộ câu lệnh, API đích, IP và độ trễ</span>
        </div>

        <div className="ch-toolbar">
          <div style={{ position: 'relative', flex: '1 1 210px' }}>
            <span className="ch-sidebar-search-ico"><SearchIcon size={14} /></span>
            <input
              type="search"
              className="ch-input"
              style={{ width: '100%', paddingLeft: 32 }}
              value={emailFilter}
              onChange={(e) => setEmailFilter(e.target.value)}
              placeholder="Lọc theo email người dùng..."
            />
          </div>
          <select className="ch-select" value={appFilter} onChange={(e) => setAppFilter(e.target.value)}>
            <option value="">Tất cả Ứng dụng</option>
            {apps.map((a) => <option key={a.appCode} value={a.appCode}>{a.appCode}</option>)}
          </select>
          <select className="ch-select" value={outcomeFilter} onChange={(e) => setOutcomeFilter(e.target.value)}>
            <option value="">Tất cả Kết quả</option>
            <option value="Allowed">Cho phép (Allowed)</option>
            <option value="ConfirmedWrite">Đã xác nhận ghi (ConfirmedWrite)</option>
            <option value="BlockedByRbac">Chặn phân quyền (BlockedByRbac)</option>
            <option value="BlockedSecurityGuard">Chặn bảo mật (BlockedSecurityGuard)</option>
          </select>
          <select className="ch-select" value={minRisk} onChange={(e) => setMinRisk(e.target.value)}>
            <option value="">Mọi điểm rủi ro</option>
            <option value="30">Rủi ro từ 30+</option>
            <option value="50">Rủi ro từ 50+</option>
            <option value="75">Rủi ro cao 75+</option>
          </select>
        </div>

        <div className="ch-table-wrap">
          {visibleEvents.length === 0 ? (
            <div className="ch-empty">{loading ? 'Đang tải nhật ký hành vi...' : 'Không có bản ghi hành vi nào phù hợp bộ lọc.'}</div>
          ) : (
            <table className="ch-table" style={{ minWidth: 1050 }}>
              <thead>
                <tr>
                  <th>Thời điểm</th>
                  <th>Người dùng</th>
                  <th>Ứng dụng</th>
                  <th style={{ minWidth: 230 }}>Câu lệnh người dùng (Prompt)</th>
                  <th>API đích</th>
                  <th>Kết quả</th>
                  <th style={{ width: 135 }}>Điểm rủi ro</th>
                  <th>Độ trễ</th>
                </tr>
              </thead>
              <tbody>
                {visibleEvents.map((ev) => (
                  <tr key={ev.id} onDoubleClick={() => setDrawerData({ kind: 'event', item: ev })}>
                    <td style={{ whiteSpace: 'nowrap', fontSize: 12, color: '#64748b' }}>{formatDateTime(ev.createdAtUtc)}</td>
                    <td>
                      <div className="ch-code" style={{ display: 'inline-block' }}>{ev.userEmail}</div>
                      <div className="ch-hint">{ev.userRoles || '—'}</div>
                    </td>
                    <td><span className="ch-badge ch-badge-slate">{ev.appCode}</span></td>
                    <td>
                      <div style={{ maxWidth: 290, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }} title={ev.promptText}>
                        {ev.promptText}
                      </div>
                      {ev.anomalyTag ? <span className="ch-badge ch-badge-red" style={{ marginTop: 3 }}>{ev.anomalyTag}</span> : null}
                    </td>
                    <td>
                      <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                        <span className={`ch-method ch-method-${String(ev.httpMethod || 'GET').toUpperCase()}`} style={{ minWidth: 44, fontSize: 10 }}>
                          {ev.httpMethod || 'GET'}
                        </span>
                        <span className="ch-code" style={{ fontSize: 11.5 }}>{ev.targetApi || '—'}</span>
                      </div>
                    </td>
                    <td><OutcomeBadge outcome={ev.outcome} /></td>
                    <td><RiskScoreBar score={ev.riskScore} /></td>
                    <td style={{ fontVariantNumeric: 'tabular-nums', whiteSpace: 'nowrap', color: '#475569' }}>
                      {ev.latencyMs ?? 0} ms
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      </section>

      {/* Right-hand Detail Drawer */}
      <DetailDrawer
        open={Boolean(drawerData)}
        title={drawerData?.kind === 'alert' ? drawerData.item.title : 'Chi tiết Nhật ký Hành vi'}
        subtitle={
          drawerData?.kind === 'alert'
            ? `${drawerData.item.ruleCode} · ${drawerData.item.userEmail}`
            : drawerData?.kind === 'event'
              ? `${drawerData.item.userEmail} · ${formatDateTime(drawerData.item.createdAtUtc)}`
              : ''
        }
        onClose={() => setDrawerData(null)}
        footer={
          drawerData?.kind === 'alert' ? (
            <>
              <button type="button" className="ch-btn ch-btn-danger" onClick={() => handleSuspendUser(drawerData.item.userEmail)}>
                Khóa quyền Chatbot user này
              </button>
              {String(drawerData.item.status).toLowerCase() !== 'resolved' ? (
                <button type="button" className="ch-btn ch-btn-primary" onClick={() => handleResolveAlert(drawerData.item)}>
                  Đánh dấu đã xử lý
                </button>
              ) : null}
            </>
          ) : drawerData?.kind === 'event' ? (
            <button type="button" className="ch-btn ch-btn-danger" onClick={() => handleSuspendUser(drawerData.item.userEmail)}>
              Khóa quyền Chatbot tài khoản này
            </button>
          ) : null
        }
      >
        {drawerData?.kind === 'event' ? (
          <>
            <div className="ch-kv-list">
              <div className="ch-kv-row"><span className="ch-kv-key">Tài khoản</span><span className="ch-kv-val">{drawerData.item.userEmail}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Vai trò</span><span className="ch-kv-val">{drawerData.item.userRoles || '—'}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Đơn vị / Tenant</span><span className="ch-kv-val">{drawerData.item.tenantId || 'Mặc định'}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Ứng dụng</span><span className="ch-kv-val">{drawerData.item.appCode}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">API đích</span><span className="ch-kv-val"><span className="ch-code">{drawerData.item.httpMethod} {drawerData.item.targetApi}</span></span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Kết quả kiểm soát</span><span className="ch-kv-val"><OutcomeBadge outcome={drawerData.item.outcome} /></span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Điểm rủi ro</span><span className="ch-kv-val"><RiskScoreBar score={drawerData.item.riskScore} /></span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Nhãn bất thường</span><span className="ch-kv-val">{drawerData.item.anomalyTag || 'Không có'}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Địa chỉ IP</span><span className="ch-kv-val mono">{drawerData.item.ipAddress || '—'}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Độ trễ phản hồi</span><span className="ch-kv-val">{drawerData.item.latencyMs ?? 0} ms</span></div>
            </div>
            <div>
              <div className="ch-label" style={{ marginBottom: 6 }}>Toàn văn câu lệnh người dùng (Prompt)</div>
              <pre className="ch-pre">{drawerData.item.promptText}</pre>
            </div>
          </>
        ) : null}

        {drawerData?.kind === 'alert' ? (
          <>
            <div className="ch-kv-list">
              <div className="ch-kv-row"><span className="ch-kv-key">Mức độ</span><span className="ch-kv-val"><SeverityBadge severity={drawerData.item.severity} /></span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Mã quy tắc</span><span className="ch-kv-val mono">{drawerData.item.ruleCode}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Tài khoản</span><span className="ch-kv-val">{drawerData.item.userEmail}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Ứng dụng</span><span className="ch-kv-val">{drawerData.item.appCode || 'Toàn hệ thống'}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Trạng thái</span><span className="ch-kv-val">{drawerData.item.status}</span></div>
              <div className="ch-kv-row"><span className="ch-kv-key">Thời điểm tạo</span><span className="ch-kv-val">{formatDateTime(drawerData.item.createdAtUtc)}</span></div>
              {drawerData.item.resolvedBy ? (
                <div className="ch-kv-row"><span className="ch-kv-key">Người xử lý</span><span className="ch-kv-val">{drawerData.item.resolvedBy} · {formatDateTime(drawerData.item.resolvedAtUtc)}</span></div>
              ) : null}
            </div>
            <div>
              <div className="ch-label" style={{ marginBottom: 6 }}>Chi tiết phân tích</div>
              <pre className="ch-pre">{drawerData.item.detail}</pre>
            </div>
          </>
        ) : null}
      </DetailDrawer>
    </div>
  );
}
