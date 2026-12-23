import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { api, toList } from '../api/client.js';
import { DetailDrawer, SeverityBadge, formatDateTime } from '../components/DetailDrawer.jsx';
import { VinaScene } from '../scene/VinaScene.jsx';
import './dashboard.css';

const nf = new Intl.NumberFormat('vi-VN');

export function DashboardPage({ onNavigate, onNavigatePath, onToast, onSummaryLoaded }) {
  const [summary, setSummary] = useState(null);
  const [failed, setFailed] = useState(false);
  const [signedOut, setSignedOut] = useState(false);
  const [selectedAlert, setSelectedAlert] = useState(null);
  const [busyId, setBusyId] = useState(null);

  const loadData = useCallback(async () => {
    setFailed(false);
    try {
      const sumData = await api.getDashboardSummary();
      setSummary(sumData);
      onSummaryLoaded?.(sumData);
    } catch (err) {
      if (err.status === 401) { setSignedOut(true); return; }
      setFailed(true);
      onToast?.(err.message || 'Không tải được dữ liệu tổng quan.', 'error');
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

  const assistants = toList(summary?.assistants7d);
  const stars = assistants.slice(0, 8);
  const days = toList(summary?.days7d);
  const answered = days.reduce((n, d) => n + d.answered, 0);
  const blocked = days.reduce((n, d) => n + d.blocked, 0);
  const peak = Math.max(1, ...days.map((d) => d.answered + d.blocked));
  const alerts = toList(summary?.recentAlerts).filter((a) => a.status === 'Open' || a.status === 'Investigating');
  const scene = useMemo(() => ({ rows: stars.map((a) => ({ value: a.answered, bad: a.blocked, name: a.appName, note: `${nf.format(a.answered)} trả lời${a.blocked ? `, ${nf.format(a.blocked)} bị chặn` : ''}` })) }), [summary]); // eslint-disable-line react-hooks/exhaustive-deps
  const todos = summary ? [
    { n: summary.openAlerts, text: 'cảnh báo đang mở', page: 'monitor', late: true },
    { n: summary.highRiskEvents24h, text: 'lượt hỏi rủi ro cao trong 24 giờ', page: 'monitor' },
    { n: summary.suspendedUsers, text: 'tài khoản đang bị khóa', page: 'rbac' }
  ].filter((t) => t.n > 0) : [];
  const wait = (height, view) => (failed
    ? <p className="nb-failed" role="alert">Không tải được phần này. <button type="button" onClick={loadData}>Thử lại</button></p>
    : summary ? view() : <div className="nb-skel" style={{ height }} role="status" aria-label="Đang tải" />);

  if (signedOut) return (
    <div className="nb" data-dash="san-khau">
      <VinaScene className="nb-scene" label="Khối não ánh sáng của các trợ lý AI" load={() => import('../scene/neural.js')} data={scene} />
      <section className="nb-front nb-signin">
        <div className="nb-hero">
          <h1><span>Đăng nhập để xem hoạt động của các trợ lý</span></h1>
          <a className="nb-go" href="/sso-signin?returnTo=%2F">Đăng nhập</a>
        </div>
      </section>
    </div>
  );

  return (
    <div className="nb" data-dash="san-khau">
      <VinaScene
        className="nb-scene"
        label="Khối não ánh sáng, mỗi cụm sáng là một trợ lý đang trả lời"
        load={() => import('../scene/neural.js')}
        data={scene}
        items={stars.map((a) => ({ label: a.appName, note: `${nf.format(a.answered)} câu đã trả lời${a.blocked ? `, ${nf.format(a.blocked)} câu bị chặn` : ''}` }))}
        onPick={(i) => stars[i] && onNavigatePath(`/registry/${encodeURIComponent(stars[i].appCode)}`)}
      />

      <section className="nb-front">
        <div className="nb-todo">
          <h2>Cần xử lý</h2>
          {wait(100, () => !summary.canSeePeople ? <p>Việc cần xử lý chỉ hiện với người quản trị.</p> : todos.length === 0 ? <p>Không có việc nào đang chờ.</p> : (
            <ul>{todos.map((t) => <li key={t.text}><button type="button" className={t.late ? 'late' : ''} onClick={() => onNavigate(t.page)}><b>{nf.format(t.n)}</b> {t.text}</button></li>)}</ul>
          ))}
        </div>
        <div className="nb-hero">
          {wait(150, () => <h1><b>{nf.format(answered)}</b><span>câu hỏi đã trả lời trong 7 ngày</span></h1>)}
          <button type="button" className="nb-go" onClick={() => onNavigate('console')}>Mở bàn hỏi đáp</button>
        </div>
        <div className="nb-week">
          <h2>Câu hỏi mỗi ngày</h2>
          {wait(120, () => (
            <>
              <ol>{days.map((d) => (
                <li key={d.date} title={`${d.answered} trả lời, ${d.blocked} bị chặn`}>
                  <b>{nf.format(d.answered + d.blocked)}</b>
                  <i className="no" style={{ height: `${(d.blocked / peak) * 74}px` }} /><i style={{ height: `${(d.answered / peak) * 74}px` }} />
                  <span>{d.date.slice(8)}/{d.date.slice(5, 7)}</span>
                </li>
              ))}</ol>
              <p className="nb-key"><i /> Đã trả lời: {nf.format(answered)} <i className="no" /> Bị chặn: {nf.format(blocked)}</p>
            </>
          ))}
        </div>
      </section>

      <section className="nb-below">
        <div>
          <h2>Cảnh báo mới nhất</h2>
          {wait(260, () => !summary.canSeePeople ? <p>Cảnh báo chỉ hiện với người quản trị.</p> : alerts.length === 0 ? <p>Không có cảnh báo nào đang mở.</p> : (
            <ul className="nb-alerts">{alerts.map((a) => (
              <li key={a.id}><button type="button" onClick={() => setSelectedAlert(a)}>
                <SeverityBadge severity={a.severity} /><strong>{a.title}</strong><span>{a.userEmail}</span><time>{formatDateTime(a.createdAtUtc)}</time>
              </button></li>
            ))}</ul>
          ))}
          <button type="button" className="nb-link" onClick={() => onNavigate('monitor')}>Xem toàn bộ nhật ký</button>
        </div>
        <div>
          <h2>Trợ lý được hỏi nhiều</h2>
          {wait(260, () => assistants.length === 0 ? <p>Chưa có câu hỏi nào trong 7 ngày.</p> : (
            <ul className="nb-rank">{assistants.slice(0, 10).map((a) => (
              <li key={a.appCode}><button type="button" onClick={() => onNavigatePath(`/registry/${encodeURIComponent(a.appCode)}`)}><strong>{a.appName}</strong><b>{nf.format(a.answered)}</b><em>{a.blocked ? `${nf.format(a.blocked)} bị chặn` : ''}</em></button></li>
            ))}</ul>
          ))}
          <button type="button" className="nb-link" onClick={() => onNavigate('registry')}>{summary ? `Kho ${nf.format(summary.totalApis)} API của ${nf.format(summary.totalApps)} ứng dụng` : 'Mở kho API'}</button>
        </div>
      </section>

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
