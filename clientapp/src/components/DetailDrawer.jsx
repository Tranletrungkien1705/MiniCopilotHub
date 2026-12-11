import React, { useEffect, useRef } from 'react';
import { CloseIcon } from './Icons.jsx';

export function DetailDrawer({ open, title, subtitle, onClose, footer, children }) {
  const downOnBackdrop = useRef(false);

  useEffect(() => {
    if (!open) return undefined;
    const onKey = (e) => {
      if (e.key === 'Escape') onClose?.();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open, onClose]);

  if (!open) return null;

  return (
    <div
      className="ch-drawer-backdrop"
      role="dialog"
      aria-modal="true"
      aria-label={title || 'Chi tiết bản ghi'}
      onMouseDown={(e) => { downOnBackdrop.current = e.target === e.currentTarget; }}
      onClick={(e) => {
        if (downOnBackdrop.current && e.target === e.currentTarget) onClose?.();
        downOnBackdrop.current = false;
      }}
    >
      <div className="ch-drawer vc-drawer" onClick={(e) => e.stopPropagation()}>
        <div className="ch-drawer-head">
          <div style={{ minWidth: 0 }}>
            <h3 className="ch-drawer-title">{title}</h3>
            {subtitle ? <div className="ch-drawer-sub">{subtitle}</div> : null}
          </div>
          <button type="button" className="ch-btn ch-btn-sm" onClick={onClose} aria-label="Đóng">
            <CloseIcon size={15} />
          </button>
        </div>
        <div className="ch-drawer-body">{children}</div>
        {footer ? <div className="ch-drawer-foot">{footer}</div> : null}
      </div>
    </div>
  );
}

export function Modal({ open, title, onClose, footer, children, width = 620 }) {
  const downOnBackdrop = useRef(false);

  useEffect(() => {
    if (!open) return undefined;
    const onKey = (e) => {
      if (e.key === 'Escape') onClose?.();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open, onClose]);

  if (!open) return null;

  return (
    <div
      className="ch-modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-label={title || 'Hộp thoại'}
      onMouseDown={(e) => { downOnBackdrop.current = e.target === e.currentTarget; }}
      onClick={(e) => {
        if (downOnBackdrop.current && e.target === e.currentTarget) onClose?.();
        downOnBackdrop.current = false;
      }}
    >
      <div className="ch-modal" style={{ width: `min(${width}px, 100%)` }} onClick={(e) => e.stopPropagation()}>
        <div className="ch-modal-head">
          <h3 className="ch-drawer-title">{title}</h3>
          <button type="button" className="ch-btn ch-btn-sm" onClick={onClose} aria-label="Đóng">
            <CloseIcon size={15} />
          </button>
        </div>
        <div className="ch-modal-body">{children}</div>
        {footer ? <div className="ch-modal-foot">{footer}</div> : null}
      </div>
    </div>
  );
}

export function RiskBadge({ level }) {
  const v = String(level || 'Low').toLowerCase();
  if (v === 'critical') return <span className="ch-badge ch-badge-red">Nghiêm trọng</span>;
  if (v === 'high') return <span className="ch-badge ch-badge-orange">Cao</span>;
  if (v === 'medium') return <span className="ch-badge ch-badge-amber">Trung bình</span>;
  return <span className="ch-badge ch-badge-green">Thấp</span>;
}

export function SeverityBadge({ severity }) {
  const v = String(severity || 'Medium').toLowerCase();
  if (v === 'critical') return <span className="ch-badge ch-badge-red">Khẩn cấp</span>;
  if (v === 'high') return <span className="ch-badge ch-badge-orange">Cao</span>;
  if (v === 'medium') return <span className="ch-badge ch-badge-amber">Trung bình</span>;
  return <span className="ch-badge ch-badge-blue">Thông tin</span>;
}

export function OutcomeBadge({ outcome }) {
  const v = String(outcome || '');
  const low = v.toLowerCase();
  if (low === 'allowed') return <span className="ch-badge ch-badge-green">Cho phép</span>;
  if (low === 'confirmedwrite' || low === 'confirmed') return <span className="ch-badge ch-badge-blue">Đã xác nhận ghi</span>;
  if (low === 'blockedbyrbac' || low === 'denied' || low === 'forbidden') return <span className="ch-badge ch-badge-amber">Chặn phân quyền (403)</span>;
  if (low === 'blockedsecurityguard' || low === 'blocked') return <span className="ch-badge ch-badge-red">Chặn bảo mật</span>;
  return <span className="ch-badge ch-badge-slate">{v || 'Không rõ'}</span>;
}

export function RiskScoreBar({ score = 0 }) {
  const n = Math.max(0, Math.min(100, Number(score) || 0));
  const color = n >= 75 ? '#dc2626' : n >= 45 ? '#ea580c' : n >= 20 ? '#d97706' : '#00703c';
  return (
    <div className="ch-risk-wrap">
      <div className="ch-risk-track">
        <div className="ch-risk-fill" style={{ width: `${n}%`, background: color }} />
      </div>
      <span style={{ fontSize: 12, fontWeight: 700, color, fontVariantNumeric: 'tabular-nums', minWidth: 26, textAlign: 'right' }}>
        {n}
      </span>
    </div>
  );
}

export function formatDateTime(val) {
  if (!val) return '—';
  try {
    const d = new Date(val);
    if (Number.isNaN(d.getTime())) return String(val);
    return d.toLocaleString('vi-VN', {
      day: '2-digit',
      month: '2-digit',
      year: 'numeric',
      hour: '2-digit',
      minute: '2-digit'
    });
  } catch {
    return String(val);
  }
}

export function prettyJson(raw) {
  if (raw == null || raw === '') return '—';
  if (typeof raw === 'object') {
    try { return JSON.stringify(raw, null, 2); } catch { return String(raw); }
  }
  try {
    return JSON.stringify(JSON.parse(String(raw)), null, 2);
  } catch {
    return String(raw);
  }
}
