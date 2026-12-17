import React, { useCallback, useEffect, useRef, useState } from 'react';
import { api, toList } from '../api/client.js';
import { ApiBookIcon, BotConsoleIcon, CheckCircleIcon, SearchIcon, SendIcon, SyncIcon } from '../components/Icons.jsx';

const QUICK_PROMPTS = [
  'Tra cứu tác dụng các API quản lý người dùng & phân quyền',
  'Giám sát hành vi người dùng hôm nay: ai bị chặn 403 hoặc có rủi ro cao?',
  'Phân quyền Manager trên MiniDMS cho staff@vinacore.vn',
  'Khóa tạm thời quyền Chatbot của tài khoản nghi vấn',
  'Liệt kê toàn bộ API tài khoản tôi được phép gọi'
];

function renderFormattedText(text) {
  return String(text || '').split('\n').map((line, i) => {
    const parts = line.split(/(\*\*[^*]+\*\*|`[^`]+`)/g);
    return (
      <div key={i} style={i > 0 ? { marginTop: 4 } : undefined}>
        {parts.map((part, idx) => {
          if (part.startsWith('**') && part.endsWith('**') && part.length > 4) {
            return <strong key={idx}>{part.slice(2, -2)}</strong>;
          }
          if (part.startsWith('`') && part.endsWith('`') && part.length > 2) {
            return <code key={idx} className="ch-code" style={{ fontSize: 11.5 }}>{part.slice(1, -1)}</code>;
          }
          return <React.Fragment key={idx}>{part}</React.Fragment>;
        })}
      </div>
    );
  });
}

export function ConsolePage({ session, onToast }) {
  const [messages, setMessages] = useState([
    {
      id: 'welcome',
      role: 'assistant',
      content:
        'Xin chào! Tôi là **Trợ lý AI Quản trị Trung tâm (CopilotHub)**. Tôi có thể tra cứu tác dụng hàm API trên 39 ứng dụng, giám sát tài khoản bị chặn 403 / rủi ro cao, và chuẩn bị lệnh phân quyền hoặc khóa tài khoản (luôn có **Thẻ Xác Nhận** trước khi ghi dữ liệu).'
    }
  ]);
  const [input, setInput] = useState('');
  const [conversationId, setConversationId] = useState(null);
  const [busy, setBusy] = useState(false);
  const [authorizedApis, setAuthorizedApis] = useState([]);
  const [apiSearch, setApiSearch] = useState('');
  const [loadingApis, setLoadingApis] = useState(true);
  const endRef = useRef(null);

  const loadAuthorizedApis = useCallback(async () => {
    if (!session?.authenticated) {
      setAuthorizedApis([]);
      setLoadingApis(false);
      return;
    }
    setLoadingApis(true);
    try {
      const data = await api.copilotApis();
      const list = Array.isArray(data) ? data : toList(data?.apis || data?.endpoints || data);
      setAuthorizedApis(list);
    } catch {
      setAuthorizedApis([]);
    } finally {
      setLoadingApis(false);
    }
  }, [session?.authenticated]);

  useEffect(() => {
    loadAuthorizedApis();
  }, [loadAuthorizedApis]);

  useEffect(() => {
    endRef.current?.scrollIntoView({ behavior: 'smooth' });
  }, [messages]);

  const sendMessage = async (promptText) => {
    const text = (promptText ?? input).trim();
    if (!text || busy) return;
    if (!session?.authenticated) {
      setMessages((prev) => [
        ...prev,
        { id: `u-${Date.now()}`, role: 'user', content: text },
        {
          id: `auth-${Date.now()}`,
          role: 'assistant',
          content: 'Vui lòng **đăng nhập tập trung MiniSSO** ở góc phải trên để AI Copilot truy xuất kho API & thực thi lệnh điều hành.',
        }
      ]);
      onToast?.('Cần đăng nhập MiniSSO để sử dụng AI Copilot.', 'warn');
      return;
    }

    setInput('');
    setMessages((prev) => [...prev, { id: `u-${Date.now()}`, role: 'user', content: text }]);
    setBusy(true);

    try {
      const data = await api.copilotChat({ message: text, conversationId });
      if (data?.conversationId) setConversationId(data.conversationId);

      setMessages((prev) => [
        ...prev,
        {
          id: `b-${Date.now()}`,
          role: 'assistant',
          content: data?.reply || 'Đã nhận phản hồi từ máy chủ AI.',
          table: data?.table || null,
          pendingAction: data?.pendingAction || null,
          blockedByRbac: Boolean(data?.blockedByRbac)
        }
      ]);
    } catch (err) {
      setMessages((prev) => [
        ...prev,
        {
          id: `err-${Date.now()}`,
          role: 'assistant',
          content: err.message || 'Không thể kết nối tới bộ máy AI Quản trị.'
        }
      ]);
    } finally {
      setBusy(false);
    }
  };

  const handleConfirm = async (msgId, actionId) => {
    if (!actionId || busy) return;
    setBusy(true);
    try {
      const data = await api.copilotConfirm(actionId);
      setMessages((prev) =>
        prev
          .map((m) =>
            m.id === msgId && m.pendingAction
              ? { ...m, pendingAction: { ...m.pendingAction, status: 'Confirmed' } }
              : m
          )
          .concat({
            id: `cf-${Date.now()}`,
            role: 'assistant',
            content: data?.reply || 'Đã xác nhận và thực thi thao tác thành công.',
            table: data?.table || null
          })
      );
      onToast?.('Đã xác nhận thực thi lệnh từ Bàn điều hành AI.', 'success');
    } catch (err) {
      onToast?.(err.message || 'Xác nhận thao tác thất bại.', 'error');
    } finally {
      setBusy(false);
    }
  };

  const handleCancel = async (msgId, actionId) => {
    if (!actionId || busy) return;
    setBusy(true);
    try {
      const data = await api.copilotCancel(actionId);
      setMessages((prev) =>
        prev
          .map((m) =>
            m.id === msgId && m.pendingAction
              ? { ...m, pendingAction: { ...m.pendingAction, status: 'Cancelled' } }
              : m
          )
          .concat({
            id: `cn-${Date.now()}`,
            role: 'assistant',
            content: data?.reply || 'Đã hủy thao tác chờ xác nhận.'
          })
      );
    } catch (err) {
      onToast?.(err.message || 'Không thể hủy thao tác.', 'error');
    } finally {
      setBusy(false);
    }
  };

  const filteredApis = apiSearch.trim()
    ? authorizedApis.filter((a) =>
        `${a.method || a.httpMethod || ''} ${a.route || a.routeTemplate || ''} ${a.summary || a.functionCitation || a.displayName || ''} ${a.appCode || ''}`
          .toLowerCase()
          .includes(apiSearch.trim().toLowerCase())
      )
    : authorizedApis;

  return (
    <div>
      <div className="ch-page-head">
        <div>
          <h1 className="ch-page-title">Bàn điều hành AI Chatbot Quản trị</h1>
          <p className="ch-page-desc">
            Tương tác trực tiếp với Trợ lý Quản trị để tra cứu trích dẫn hàm, giám sát rủi ro hành vi và thực thi phân quyền có bước xác nhận hai lớp.
          </p>
        </div>
        <div className="ch-head-actions">
          <button
            type="button"
            className="ch-btn"
            onClick={() => {
              setConversationId(null);
              setMessages([
                {
                  id: 'welcome-reset',
                  role: 'assistant',
                  content: 'Đã bắt đầu phiên hội thoại mới. Hãy chọn một gợi ý bên dưới hoặc nhập yêu cầu của bạn.'
                }
              ]);
            }}
          >
            + Hội thoại mới
          </button>
          <button type="button" className="ch-btn ch-btn-soft" onClick={loadAuthorizedApis} disabled={loadingApis}>
            <SyncIcon size={15} />
            <span>Tải lại API được cấp quyền</span>
          </button>
        </div>
      </div>

      <div className="ch-console-layout">
        {/* Main Interactive Chat Panel */}
        <section className="ch-card ch-chat-panel">
          <div className="ch-card-header">
            <h3 className="ch-card-title">
              <BotConsoleIcon size={17} />
              <span>CopilotHub · Trợ lý Phân quyền &amp; Giám sát</span>
            </h3>
            <span className="ch-badge ch-badge-green">Bảo vệ xác nhận trước khi ghi</span>
          </div>

          <div className="ch-chat-messages">
            {messages.map((m) => (
              <div key={m.id} className={`ch-msg ${m.role === 'user' ? 'ch-msg-user' : 'ch-msg-bot'}`}>
                {renderFormattedText(m.content)}

                {/* Structured Table inside Chat Reply */}
                {m.table && Array.isArray(m.table.columns) && Array.isArray(m.table.rows) && m.table.rows.length > 0 ? (
                  <div className="ch-table-wrap" style={{ marginTop: 10, border: '1px solid #e2e8f0', borderRadius: 8 }}>
                    <table className="ch-table" style={{ fontSize: 12 }}>
                      <thead>
                        <tr>
                          {m.table.columns.map((col, idx) => <th key={idx}>{col}</th>)}
                        </tr>
                      </thead>
                      <tbody>
                        {m.table.rows.map((row, rIdx) => (
                          <tr key={rIdx} style={{ cursor: 'default' }}>
                            {row.map((cell, cIdx) => <td key={cIdx}>{cell}</td>)}
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                ) : null}

                {/* Confirm-Before-Write Action Card */}
                {m.pendingAction ? (
                  <div className="ch-confirm-card">
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8, marginBottom: 6 }}>
                      <strong style={{ color: '#92400e', fontSize: 13 }}>
                        Thẻ Xác Nhận Thao Tác: {m.pendingAction.title || m.pendingAction.actionType || 'Ghi dữ liệu'}
                      </strong>
                      <span className={`ch-badge ${m.pendingAction.status === 'Confirmed' ? 'ch-badge-green' : m.pendingAction.status === 'Cancelled' ? 'ch-badge-slate' : 'ch-badge-amber'}`}>
                        {m.pendingAction.status === 'Confirmed'
                          ? 'Đã thực thi'
                          : m.pendingAction.status === 'Cancelled'
                            ? 'Đã hủy'
                            : 'Chờ xác nhận'}
                      </span>
                    </div>
                    {m.pendingAction.summary ? (
                      <div style={{ fontSize: 12.5, color: '#78350f', marginBottom: 8 }}>{m.pendingAction.summary}</div>
                    ) : null}
                    {m.pendingAction.fields && typeof m.pendingAction.fields === 'object' ? (
                      <div style={{ display: 'grid', gap: 4, marginBottom: 10, fontSize: 12 }}>
                        {Object.entries(m.pendingAction.fields).map(([k, v]) => (
                          <div key={k} style={{ display: 'flex', justifyContent: 'space-between', gap: 8, borderBottom: '1px dashed #fde68a', paddingBottom: 3 }}>
                            <span style={{ color: '#92400e', fontWeight: 600 }}>{k}</span>
                            <span style={{ color: '#0f172a', fontWeight: 600 }}>{String(v)}</span>
                          </div>
                        ))}
                      </div>
                    ) : null}
                    {(!m.pendingAction.status || m.pendingAction.status === 'Pending') ? (
                      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                        <button
                          type="button"
                          className="ch-btn ch-btn-sm ch-btn-primary"
                          disabled={busy}
                          onClick={() => handleConfirm(m.id, m.pendingAction.actionId || m.pendingAction.id)}
                        >
                          <CheckCircleIcon size={14} />
                          <span>Xác nhận thực thi</span>
                        </button>
                        <button
                          type="button"
                          className="ch-btn ch-btn-sm"
                          disabled={busy}
                          onClick={() => handleCancel(m.id, m.pendingAction.actionId || m.pendingAction.id)}
                        >
                          Hủy thao tác
                        </button>
                      </div>
                    ) : null}
                  </div>
                ) : null}
              </div>
            ))}
            {busy ? (
              <div className="ch-msg ch-msg-bot" style={{ color: '#64748b', fontStyle: 'italic' }}>
                Đang xử lý yêu cầu và kiểm tra quyền thực thi...
              </div>
            ) : null}
            <div ref={endRef} />
          </div>

          {/* Quick Prompt Chips */}
          <div className="ch-chat-chips">
            {QUICK_PROMPTS.map((prompt) => (
              <button
                key={prompt}
                type="button"
                className="ch-chip"
                disabled={busy}
                onClick={() => sendMessage(prompt)}
              >
                {prompt}
              </button>
            ))}
          </div>

          {/* Input Bar */}
          <form
            className="ch-chat-input-bar"
            onSubmit={(e) => {
              e.preventDefault();
              sendMessage();
            }}
          >
            <input
              type="text"
              className="ch-input"
              style={{ flex: 1 }}
              value={input}
              onChange={(e) => setInput(e.target.value)}
              placeholder="Nhập câu hỏi tra cứu API, giám sát rủi ro hoặc lệnh phân quyền..."
              disabled={busy}
            />
            <button type="submit" className="ch-btn ch-btn-primary" disabled={busy || !input.trim()}>
              <SendIcon size={15} />
              <span>Gửi lệnh</span>
            </button>
          </form>
        </section>

        {/* Side Panel: Authorized APIs for current account */}
        <aside className="ch-card" style={{ display: 'flex', flexDirection: 'column', maxHeight: 'calc(100dvh - 178px)', minHeight: 540 }}>
          <div className="ch-card-header" style={{ padding: '13px 15px' }}>
            <h3 className="ch-card-title" style={{ fontSize: 13.5 }}>
              <ApiBookIcon size={15} />
              <span>API tài khoản được phép gọi ({authorizedApis.length})</span>
            </h3>
          </div>
          <div style={{ padding: '10px 12px 6px' }}>
            <div style={{ position: 'relative' }}>
              <span className="ch-sidebar-search-ico"><SearchIcon size={14} /></span>
              <input
                type="search"
                className="ch-sidebar-search"
                value={apiSearch}
                onChange={(e) => setApiSearch(e.target.value)}
                placeholder="Lọc API được cấp quyền..."
              />
            </div>
          </div>
          <div style={{ flex: 1, overflowY: 'auto', padding: '6px 12px 12px', display: 'flex', flexDirection: 'column', gap: 8 }}>
            {filteredApis.length === 0 ? (
              <div className="ch-empty" style={{ padding: 20 }}>
                {loadingApis ? 'Đang tải danh sách API...' : 'Không có API phù hợp.'}
              </div>
            ) : (
              filteredApis.slice(0, 60).map((item, idx) => {
                const method = item.httpMethod || item.method || 'GET';
                const route = item.routeTemplate || item.route || '';
                const desc = item.functionCitation || item.summary || item.displayName || '';
                return (
                  <button
                    key={item.id || `${method}-${route}-${idx}`}
                    type="button"
                    onClick={() => sendMessage(`Giải thích chi tiết tác dụng và cách gọi API ${method} ${route}`)}
                    style={{
                      textAlign: 'left',
                      padding: '9px 10px',
                      borderRadius: 8,
                      border: '1px solid #e2e8f0',
                      background: '#f8fafc',
                      cursor: 'pointer',
                      fontFamily: 'inherit'
                    }}
                  >
                    <div style={{ display: 'flex', alignItems: 'center', gap: 6, marginBottom: 4 }}>
                      <span className={`ch-method ch-method-${String(method).toUpperCase()}`} style={{ minWidth: 44, fontSize: 10 }}>
                        {method}
                      </span>
                      <span style={{ fontSize: 11.5, fontFamily: 'JetBrains Mono, monospace', color: '#0f172a', wordBreak: 'break-all' }}>
                        {route}
                      </span>
                    </div>
                    {desc ? (
                      <div style={{ fontSize: 12, color: '#475569', lineHeight: 1.4 }}>{desc}</div>
                    ) : null}
                  </button>
                );
              })
            )}
          </div>
        </aside>
      </div>
    </div>
  );
}
