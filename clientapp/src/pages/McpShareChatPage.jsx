import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { api } from '../api/client.js';
import {
  AlertTriangleIcon,
  ApiBookIcon,
  BotConsoleIcon,
  CheckCircleIcon,
  ChevronDownIcon,
  ChevronRightIcon,
  ClockIcon,
  CopyIcon,
  KeyVaultIcon,
  SendIcon,
  SparklesIcon,
  SyncIcon,
  TerminalIcon
} from '../components/Icons.jsx';
import { formatDateTime } from '../components/DetailDrawer.jsx';

function formatCountdown(totalSeconds) {
  const s = Math.max(0, Math.floor(Number(totalSeconds) || 0));
  if (s <= 0) return '00:00:00 (Hết hạn)';
  const d = Math.floor(s / 86400);
  const h = Math.floor((s % 86400) / 3600);
  const m = Math.floor((s % 3600) / 60);
  const sec = s % 60;
  const pad = (n) => String(n).padStart(2, '0');
  if (d > 0) return `${d} ngày ${pad(h)}:${pad(m)}:${pad(sec)}`;
  return `${pad(h)}:${pad(m)}:${pad(sec)}`;
}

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

export function McpShareChatPage() {
  const initialToken = useMemo(() => {
    const sp = new URLSearchParams(window.location.search);
    return (sp.get('token') || '').trim();
  }, []);

  const [token, setToken] = useState(initialToken);
  const [tokenInput, setTokenInput] = useState(initialToken);
  const [loading, setLoading] = useState(Boolean(initialToken));
  const [info, setInfo] = useState(null);
  const [errorState, setErrorState] = useState(null);
  const [remainingSeconds, setRemainingSeconds] = useState(0);
  const [mcpTools, setMcpTools] = useState([]);
  const [protocolVersion, setProtocolVersion] = useState('2024-11-05');
  const [configOpen, setConfigOpen] = useState(false);
  const [copiedKey, setCopiedKey] = useState('');
  const [toast, setToast] = useState(null);

  const [messages, setMessages] = useState([]);
  const [input, setInput] = useState('');
  const [selectedTool, setSelectedTool] = useState('ask_mcp_chatbot');
  const [busy, setBusy] = useState(false);
  const messagesBoxRef = useRef(null);

  const showToast = useCallback((message, tone = 'info') => {
    setToast({ message, tone });
    setTimeout(() => setToast(null), 3200);
  }, []);

  const copyToClipboard = async (label, text, key) => {
    try {
      await navigator.clipboard.writeText(text);
      setCopiedKey(key);
      showToast(`Đã sao chép ${label}.`, 'success');
      setTimeout(() => setCopiedKey((p) => (p === key ? '' : p)), 2000);
    } catch {
      showToast('Trình duyệt không cho phép tự sao chép — hãy chọn và copy thủ công.', 'error');
    }
  };

  const connectWithToken = useCallback(async (rawTok) => {
    const clean = (rawTok || '').trim();
    if (!clean) {
      setInfo(null);
      setErrorState(null);
      setMcpTools([]);
      setLoading(false);
      return;
    }

    setLoading(true);
    setErrorState(null);
    try {
      const infoRes = await api.getMcpInfo(clean);
      if (!infoRes.ok || !infoRes.data?.valid) {
        setInfo(infoRes.data || null);
        setMcpTools([]);
        setRemainingSeconds(0);
        setErrorState({
          code: infoRes.data?.error || `HTTP_${infoRes.status}`,
          status: infoRes.data?.status || 'Invalid',
          message: infoRes.data?.message || 'Token MCP không hợp lệ, đã hết hạn hoặc bị thu hồi.'
        });
        return;
      }

      const d = infoRes.data;
      setInfo(d);
      setRemainingSeconds(d.remainingSeconds ?? 0);

      // Perform real MCP JSON-RPC 2.0 handshake: initialize + tools/list
      const [initRes, toolsRes] = await Promise.all([
        api.callMcpRpc(clean, 'initialize', {
          protocolVersion: '2024-11-05',
          clientInfo: { name: 'VinaCore-MCP-WebPortal', version: '1.0.0' }
        }, 1),
        api.callMcpRpc(clean, 'tools/list', {}, 2)
      ]);

      if (initRes.ok && initRes.data?.result?.protocolVersion) {
        setProtocolVersion(initRes.data.result.protocolVersion);
      }
      const rpcTools = toolsRes.ok && Array.isArray(toolsRes.data?.result?.tools)
        ? toolsRes.data.result.tools
        : (Array.isArray(d.tools) ? d.tools : []);
      setMcpTools(rpcTools);

      const allowedAppsLabel = d.allowedApps === '*' ? 'Tất cả 39 ứng dụng VinaCore' : d.allowedApps;
      setMessages([
        {
          id: 'mcp-welcome',
          role: 'assistant',
          toolName: 'initialize',
          content: `Kết nối thành công tới **VinaCore MiniCopilotHub MCP** (JSON-RPC 2.0 · \`${initRes.data?.result?.protocolVersion || '2024-11-05'}\`).\nToken **${d.name}** đang hoạt động trong phạm vi: **${allowedAppsLabel}** · Phương thức: \`${d.allowedMethods}\` · Vai trò: \`${d.allowedRoles}\`.\nHãy chọn một câu hỏi gợi ý hoặc nhập yêu cầu bên dưới!`
        }
      ]);
    } catch (err) {
      setErrorState({
        code: 'NETWORK_ERROR',
        status: 'Error',
        message: err.message || 'Không thể kết nối tới máy chủ MCP.'
      });
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (token) {
      connectWithToken(token);
    }
  }, [token, connectWithToken]);

  // Live 1-second countdown timer
  useEffect(() => {
    if (!info?.valid || !info?.expiresAtUtc) return undefined;
    const tick = () => {
      const diff = Math.max(0, Math.floor((new Date(info.expiresAtUtc).getTime() - Date.now()) / 1000));
      setRemainingSeconds(diff);
      if (diff <= 0) {
        setErrorState({
          code: 'MCP_TOKEN_EXPIRED',
          status: 'Expired',
          message: 'Token MCP đã hết hạn sử dụng — vui lòng liên hệ Quản trị viên để gia hạn hoặc cấp lại.'
        });
      }
    };
    tick();
    const iv = setInterval(tick, 1000);
    return () => clearInterval(iv);
  }, [info]);

  useEffect(() => {
    const box = messagesBoxRef.current;
    if (box) {
      box.scrollTop = box.scrollHeight;
    }
  }, [messages]);

  const handleApplyToken = (e) => {
    e.preventDefault();
    const clean = tokenInput.trim();
    if (!clean) return;
    const nextUrl = `/mcp-chat?token=${encodeURIComponent(clean)}`;
    if (window.location.pathname + window.location.search !== nextUrl) {
      window.history.replaceState(null, '', nextUrl);
    }
    if (clean === token) {
      connectWithToken(clean);
    } else {
      setToken(clean);
    }
  };

  const quickPrompts = useMemo(() => {
    const apps = String(info?.allowedApps || '*').split(',').map((s) => s.trim()).filter(Boolean);
    const firstApp = apps[0] && apps[0] !== '*' ? apps[0] : 'MiniDMS';
    return [
      { label: 'Danh sách App được cấp quyền', tool: 'list_scoped_apps', args: {}, display: 'Liệt kê các ứng dụng & số API trong phạm vi Token MCP' },
      { label: `Tra cứu API trên ${firstApp}`, tool: 'search_api_citations', args: { query: firstApp, appCode: firstApp }, display: `Tra cứu trích dẫn hàm API của ${firstApp}` },
      { label: 'Hỏi Chatbot MCP nghiệp vụ', tool: 'ask_mcp_chatbot', args: { message: `Tra cứu các API chính và chức năng hỗ trợ trên ${firstApp}` }, display: `Tra cứu các API chính và chức năng hỗ trợ trên ${firstApp}` },
      { label: 'Kiểm tra gọi API có RBAC', tool: 'call_scoped_api', args: { appCode: firstApp, routeTemplate: '/healthz', httpMethod: 'GET' }, display: `Gọi thử GET /healthz trên ${firstApp} (kiểm định RBAC)` }
    ];
  }, [info]);

  const invokeMcpTool = async (toolName, args, userDisplayText) => {
    if (!token || busy || errorState) return;
    setBusy(true);
    setMessages((prev) => [
      ...prev,
      { id: `u-${Date.now()}`, role: 'user', content: userDisplayText, toolName }
    ]);

    try {
      const rpcRes = await api.callMcpRpc(token, 'tools/call', { name: toolName, arguments: args }, Date.now());
      if (!rpcRes.ok) {
        const errCode = rpcRes.data?.errorCode || rpcRes.data?.error?.data?.errorCode || `HTTP_${rpcRes.status}`;
        const errMsg = rpcRes.data?.error?.message || `Yêu cầu MCP thất bại (HTTP ${rpcRes.status}).`;
        if (rpcRes.status === 401 || rpcRes.status === 429) {
          setErrorState({ code: errCode, status: rpcRes.status === 429 ? 'QuotaExceeded' : 'Expired', message: errMsg });
        }
        setMessages((prev) => [
          ...prev,
          { id: `err-${Date.now()}`, role: 'assistant', toolName, isError: true, content: errMsg }
        ]);
        return;
      }

      const result = rpcRes.data?.result || {};
      const textContent = Array.isArray(result.content)
        ? result.content.map((c) => c.text).filter(Boolean).join('\n')
        : (rpcRes.data?.error?.message || 'Đã nhận phản hồi từ MCP Server.');
      const sc = result.structuredContent || null;

      if (sc && typeof sc.usedCalls === 'number') {
        setInfo((prev) => (prev ? { ...prev, usedCalls: sc.usedCalls, maxCalls: sc.maxCalls ?? prev.maxCalls } : prev));
      }

      setMessages((prev) => [
        ...prev,
        {
          id: `b-${Date.now()}`,
          role: 'assistant',
          toolName,
          isError: Boolean(result.isError),
          content: textContent,
          table: sc?.table || null,
          structuredContent: sc
        }
      ]);
    } catch (err) {
      setMessages((prev) => [
        ...prev,
        { id: `err-${Date.now()}`, role: 'assistant', toolName, isError: true, content: err.message || 'Lỗi kết nối MCP Server.' }
      ]);
    } finally {
      setBusy(false);
    }
  };

  const handleSendInput = async (e) => {
    e?.preventDefault();
    const text = input.trim();
    if (!text || busy) return;
    setInput('');

    if (selectedTool === 'search_api_citations') {
      await invokeMcpTool('search_api_citations', { query: text }, text);
    } else if (selectedTool === 'list_scoped_apps') {
      await invokeMcpTool('list_scoped_apps', { category: text }, text);
    } else {
      await invokeMcpTool('ask_mcp_chatbot', { message: text }, text);
    }
  };

  const appChips = String(info?.allowedApps || '').split(',').map((s) => s.trim()).filter(Boolean);
  const methodChips = String(info?.allowedMethods || '').split(',').map((s) => s.trim()).filter(Boolean);
  const usedCalls = info?.usedCalls ?? 0;
  const maxCalls = info?.maxCalls ?? 0;
  const quotaPct = maxCalls > 0 ? Math.min(100, Math.round((usedCalls / maxCalls) * 100)) : 0;

  return (
    <div className="ch-mcp-portal">
      {/* Clean Standalone Top Header */}
      <header className="ch-mcp-topbar">
        <div className="ch-mcp-topbar-inner">
          <div className="ch-brand-block">
            <span className="ch-brand-mark" aria-hidden="true">MCP</span>
            <div style={{ minWidth: 0 }}>
              <div className="ch-brand-name">VinaCore MCP Chatbot Portal</div>
              <div className="ch-brand-sub">Cổng Hội thoại AI Chuẩn MCP JSON-RPC 2.0 · Xác thực bằng Token có hạn dùng</div>
            </div>
          </div>

          <div style={{ display: 'flex', alignItems: 'center', gap: 10, flexWrap: 'wrap' }}>
            {info?.valid && !errorState ? (
              <span className={`ch-badge ${remainingSeconds < 3600 ? 'ch-badge-amber' : 'ch-badge-green'}`} style={{ padding: '5px 10px', fontSize: 12 }}>
                <ClockIcon size={13} />
                <span>Còn hạn: {formatCountdown(remainingSeconds)}</span>
              </span>
            ) : null}
            <span className="ch-badge ch-badge-blue">MCP {protocolVersion}</span>
            <button
              type="button"
              className="ch-btn ch-btn-sm"
              onClick={() => connectWithToken(token)}
              disabled={loading || !token}
            >
              <SyncIcon size={13} />
              <span>Làm mới phiên</span>
            </button>
          </div>
        </div>
      </header>

      <main className="ch-mcp-main">
        {/* Manual Token Input Bar (shown if no token OR error, or collapsible switcher) */}
        {!token || errorState ? (
          <section className="ch-card" style={{ marginBottom: 16 }}>
            <div className="ch-card-body">
              {errorState ? (
                <div className="ch-mcp-error-banner" role="alert">
                  <div style={{ display: 'flex', alignItems: 'flex-start', gap: 10 }}>
                    <AlertTriangleIcon size={20} />
                    <div>
                      <div style={{ fontWeight: 800, fontSize: 14.5 }}>
                        Token MCP đã hết hạn hoặc bị thu hồi — vui lòng liên hệ Quản trị viên để gia hạn/cấp lại.
                      </div>
                      <div style={{ fontSize: 13, marginTop: 4 }}>
                        Chi tiết: <strong>{errorState.code}</strong> — {errorState.message}
                      </div>
                    </div>
                  </div>
                </div>
              ) : null}

              <form onSubmit={handleApplyToken} style={{ display: 'flex', gap: 10, flexWrap: 'wrap', alignItems: 'flex-end', marginTop: errorState ? 14 : 0 }}>
                <div className="ch-field" style={{ flex: '1 1 340px' }}>
                  <label className="ch-label">Dán Token MCP chia sẻ (định dạng vc_mcp_...)</label>
                  <input
                    className="ch-input mono"
                    style={{ width: '100%' }}
                    value={tokenInput}
                    onChange={(e) => setTokenInput(e.target.value)}
                    placeholder="vc_mcp_..."
                  />
                </div>
                <button type="submit" className="ch-btn ch-btn-primary" disabled={loading || !tokenInput.trim()}>
                  <KeyVaultIcon size={15} />
                  <span>{loading ? 'Đang kiểm tra Token...' : 'Kết nối MCP Chatbot'}</span>
                </button>
              </form>
            </div>
          </section>
        ) : null}

        {/* Active Token Scope Summary + Collapsible IDE JSON Config */}
        {info?.valid && !errorState ? (
          <>
            <section className="ch-card ch-mcp-scope-card" style={{ marginBottom: 16 }}>
              <div className="ch-card-body" style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', gap: 12, flexWrap: 'wrap' }}>
                  <div>
                    <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                      <span className="ch-badge ch-badge-green"><CheckCircleIcon size={12} /> Phiên MCP đang hoạt động</span>
                      <h1 style={{ margin: 0, fontSize: 18, fontWeight: 800, color: '#0f172a' }}>{info.name}</h1>
                    </div>
                    <div className="ch-hint" style={{ marginTop: 4 }}>
                      Người nhận: <strong>{info.recipientEmail}</strong> · Hết hạn lúc: <strong>{formatDateTime(info.expiresAtUtc)}</strong> · Vai trò hiệu lực: <strong style={{ color: '#0369a1' }}>{info.allowedRoles}</strong>
                    </div>
                  </div>

                  {/* Quota Meter */}
                  <div className="ch-mcp-quota-box">
                    <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 12, fontWeight: 700, marginBottom: 4 }}>
                      <span>Hạn mức lượt gọi MCP</span>
                      <span style={{ fontVariantNumeric: 'tabular-nums', color: '#00703c' }}>
                        {usedCalls} / {maxCalls === 0 ? 'Không giới hạn' : maxCalls}
                      </span>
                    </div>
                    <div className="ch-risk-track" style={{ height: 7 }}>
                      <div
                        className="ch-risk-fill"
                        style={{
                          width: maxCalls > 0 ? `${quotaPct}%` : '18%',
                          background: quotaPct >= 90 ? '#dc2626' : '#00703c'
                        }}
                      />
                    </div>
                  </div>
                </div>

                {/* Allowed Apps & Methods chips */}
                <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center', justifyContent: 'space-between' }}>
                  <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap', alignItems: 'center' }}>
                    <span className="ch-label" style={{ marginRight: 2 }}>Phạm vi App:</span>
                    {appChips.map((app) => (
                      <span key={app} className="ch-badge ch-badge-green">
                        {app === '*' ? 'Tất cả 39 app (*)' : app}
                      </span>
                    ))}
                    <span className="ch-label" style={{ marginLeft: 8, marginRight: 2 }}>HTTP:</span>
                    {methodChips.map((m) => (
                      <span key={m} className={`ch-method ch-method-${m}`} style={{ minWidth: 42, fontSize: 10.5 }}>{m}</span>
                    ))}
                  </div>

                  <button
                    type="button"
                    className="ch-btn ch-btn-sm ch-btn-soft"
                    onClick={() => setConfigOpen((v) => !v)}
                    aria-expanded={configOpen}
                  >
                    <TerminalIcon size={14} />
                    <span>Cấu hình MCP JSON cho IDE / Claude / Cursor</span>
                    {configOpen ? <ChevronDownIcon size={14} /> : <ChevronRightIcon size={14} />}
                  </button>
                </div>

                {/* Collapsible MCP Client Config Box */}
                {configOpen ? (
                  <div className="ch-share-box" style={{ marginTop: 4 }}>
                    <div className="ch-share-box-head">
                      <strong style={{ fontSize: 12.5 }}>Dán đoạn JSON dưới đây vào tệp cấu hình MCP của Antigravity, Claude Desktop, Cursor hoặc VS Code:</strong>
                      <div style={{ display: 'flex', gap: 6 }}>
                        <button
                          type="button"
                          className="ch-btn ch-btn-xs"
                          onClick={() => copyToClipboard('MCP Endpoint URL', info.mcpEndpointUrl || '', 'ep')}
                        >
                          <CopyIcon size={12} />
                          <span>{copiedKey === 'ep' ? 'Đã copy URL!' : 'Copy Endpoint URL'}</span>
                        </button>
                        <button
                          type="button"
                          className="ch-btn ch-btn-xs ch-btn-primary"
                          onClick={() => copyToClipboard('JSON cấu hình MCP', info.mcpClientConfigJson || '', 'json')}
                        >
                          <CopyIcon size={12} />
                          <span>{copiedKey === 'json' ? 'Đã copy JSON!' : 'Copy JSON'}</span>
                        </button>
                      </div>
                    </div>
                    <pre className="ch-pre" style={{ fontSize: 11.5 }}>{info.mcpClientConfigJson}</pre>
                  </div>
                ) : null}
              </div>
            </section>

            {/* Interactive MCP Chatbot Layout */}
            <div className="ch-console-layout">
              {/* Left: Live MCP JSON-RPC 2.0 Chat Panel */}
              <section className="ch-card ch-chat-panel" style={{ height: 'calc(100dvh - 280px)', minHeight: 490 }}>
                <div className="ch-card-header">
                  <h2 className="ch-card-title">
                    <BotConsoleIcon size={17} />
                    <span>MCP Chatbot Trực tuyến (JSON-RPC 2.0)</span>
                  </h2>
                  <div style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
                    <span className="ch-hint">Công cụ mặc định:</span>
                    <select
                      className="ch-select"
                      style={{ minHeight: 30, fontSize: 12, padding: '3px 8px' }}
                      value={selectedTool}
                      onChange={(e) => setSelectedTool(e.target.value)}
                    >
                      <option value="ask_mcp_chatbot">ask_mcp_chatbot (Hỏi đáp tự nhiên)</option>
                      <option value="search_api_citations">search_api_citations (Tra cứu trích dẫn API)</option>
                      <option value="list_scoped_apps">list_scoped_apps (Danh sách App)</option>
                    </select>
                  </div>
                </div>

                <div className="ch-chat-messages" ref={messagesBoxRef}>
                  {messages.map((m) => (
                    <div
                      key={m.id}
                      className={`ch-msg ${m.role === 'user' ? 'ch-msg-user' : 'ch-msg-bot'}`}
                      style={m.isError ? { borderColor: '#fecaca', background: '#fef2f2', color: '#991b1b' } : undefined}
                    >
                      {m.role === 'assistant' && m.toolName ? (
                        <div style={{ display: 'flex', alignItems: 'center', gap: 6, marginBottom: 6 }}>
                          <span className={`ch-badge ${m.isError ? 'ch-badge-red' : 'ch-badge-green'}`} style={{ fontSize: 10.5 }}>
                            MCP · {m.toolName}
                          </span>
                          {m.structuredContent?.blockedByRbac ? (
                            <span className="ch-badge ch-badge-red" style={{ fontSize: 10.5 }}>RBAC Scope Guard</span>
                          ) : null}
                        </div>
                      ) : null}

                      {renderFormattedText(m.content)}

                      {m.table && Array.isArray(m.table.columns) && Array.isArray(m.table.rows) && m.table.rows.length > 0 ? (
                        <div className="ch-table-wrap" style={{ marginTop: 10, border: '1px solid #e2e8f0', borderRadius: 8, background: '#ffffff' }}>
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
                    </div>
                  ))}
                  {busy ? (
                    <div className="ch-msg ch-msg-bot" style={{ color: '#64748b' }}>
                      Đang gọi MCP JSON-RPC 2.0 (<code className="ch-code">POST /mcp</code>)...
                    </div>
                  ) : null}
                </div>

                {/* Quick Prompt Chips */}
                <div className="ch-mcp-quick-row">
                  {quickPrompts.map((qp) => (
                    <button
                      key={qp.label}
                      type="button"
                      className="ch-preset-btn"
                      disabled={busy}
                      onClick={() => invokeMcpTool(qp.tool, qp.args, qp.display)}
                    >
                      <SparklesIcon size={12} />
                      <span>{qp.label}</span>
                    </button>
                  ))}
                </div>

                <form className="ch-chat-input-bar" onSubmit={handleSendInput}>
                  <input
                    className="ch-input"
                    style={{ flex: 1 }}
                    value={input}
                    onChange={(e) => setInput(e.target.value)}
                    disabled={busy}
                    placeholder="Nhập câu hỏi về API, nghiệp vụ trong phạm vi Token MCP..."
                  />
                  <button type="submit" className="ch-btn ch-btn-primary" disabled={busy || !input.trim()}>
                    <SendIcon size={15} />
                    <span>Gửi MCP</span>
                  </button>
                </form>
              </section>

              {/* Right: Live MCP Tools & Scoped Apps Inspector */}
              <aside style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
                <section className="ch-card">
                  <div className="ch-card-header">
                    <h3 className="ch-card-title">
                      <TerminalIcon size={15} />
                      <span>Công cụ MCP ({mcpTools.length})</span>
                    </h3>
                    <span className="ch-badge ch-badge-green">tools/list</span>
                  </div>
                  <div className="ch-card-body" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
                    {mcpTools.map((tool) => (
                      <div key={tool.name} className="ch-mcp-tool-card">
                        <div style={{ fontWeight: 700, fontSize: 12.5, color: '#00703c', fontFamily: "'JetBrains Mono', monospace" }}>
                          {tool.name}
                        </div>
                        <div style={{ fontSize: 12, color: '#475569', marginTop: 3, lineHeight: 1.45 }}>
                          {tool.description}
                        </div>
                      </div>
                    ))}
                  </div>
                </section>

                <section className="ch-card">
                  <div className="ch-card-header">
                    <h3 className="ch-card-title">
                      <ApiBookIcon size={15} />
                      <span>Tài nguyên ({(info.scopedApps || []).length} App)</span>
                    </h3>
                    <span className="ch-badge ch-badge-blue">resources/list</span>
                  </div>
                  <div className="ch-card-body" style={{ display: 'flex', flexDirection: 'column', gap: 8, maxHeight: 240, overflowY: 'auto' }}>
                    {(info.scopedApps || []).map((a) => (
                      <div key={a.appCode} style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', fontSize: 12.5, padding: '6px 8px', background: '#f8fafc', borderRadius: 7, border: '1px solid #e2e8f0' }}>
                        <div>
                          <div style={{ fontWeight: 700, color: '#0f172a' }}>{a.appCode}</div>
                          <div className="ch-hint">{a.category}</div>
                        </div>
                        <span className="ch-badge ch-badge-slate">{a.endpointCount} API</span>
                      </div>
                    ))}
                  </div>
                </section>
              </aside>
            </div>
          </>
        ) : null}
      </main>

      {toast ? (
        <div className={`ch-toast ${toast.tone || ''}`} role="status">{toast.message}</div>
      ) : null}
    </div>
  );
}
