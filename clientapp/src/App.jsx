import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  VinaCopilotDrawer,
  VinaI18nProvider,
  VinaLanguageSwitcher,
  VinaNotifBell,
  VinaRowDetailHost
} from './vinacore-ui/index.js';
import { VinaSkyTopbar } from './vinacore-ui/components/VinaSkyTopbar.jsx';
import { api } from './api/client.js';
import {
  ActivityRadarIcon,
  ApiBookIcon,
  BotConsoleIcon,
  DashboardIcon,
  KeyVaultIcon,
  LogOutIcon,
  ShieldUsersIcon
} from './components/Icons.jsx';
import { Modal } from './components/DetailDrawer.jsx';
import { DashboardPage } from './pages/DashboardPage.jsx';
import { RegistryPage } from './pages/RegistryPage.jsx';
import { AppRegistryDetailPage } from './pages/AppRegistryDetailPage.jsx';
import { RbacPage } from './pages/RbacPage.jsx';
import { VaultPage } from './pages/VaultPage.jsx';
import { MonitorPage } from './pages/MonitorPage.jsx';
import { AlertDetailPage } from './pages/AlertDetailPage.jsx';
import { ConsolePage } from './pages/ConsolePage.jsx';
import { McpShareChatPage } from './pages/McpShareChatPage.jsx';

const NAV_GROUPS = [
  {
    key: 'overview',
    label: 'Điều hành AI',
    items: [
      { key: 'dashboard', path: '/', label: 'Tổng quan Trung tâm AI', icon: DashboardIcon },
      { key: 'console', path: '/console', label: 'Bàn điều hành Chatbot', icon: BotConsoleIcon }
    ]
  },
  {
    key: 'catalog',
    label: 'Kho API & Phân quyền',
    items: [
      { key: 'registry', path: '/registry', label: 'Kho API & Trích dẫn Hàm', icon: ApiBookIcon },
      { key: 'rbac', path: '/rbac', label: 'Phân quyền & Chatbot', icon: ShieldUsersIcon },
      { key: 'vault', path: '/vault', label: 'Kho Token & AI API Key', icon: KeyVaultIcon }
    ]
  },
  {
    key: 'security',
    label: 'Giám sát & An toàn',
    items: [
      { key: 'monitor', path: '/monitor', label: 'Giám sát Hành vi & Cảnh báo', icon: ActivityRadarIcon }
    ]
  }
];

const ALL_NAV_ITEMS = NAV_GROUPS.flatMap((g) => g.items.map((it) => ({ ...it, groupLabel: g.label })));

function parseRouteFromLocation(pathname, search = '') {
  const p = String(pathname || '/').replace(/\/+$/, '') || '/';
  const sp = new URLSearchParams(search || '');
  if (p.startsWith('/registry/')) {
    const appCode = decodeURIComponent(p.slice('/registry/'.length));
    return { page: 'registry-detail', navKey: 'registry', appCode, endpointId: sp.get('endpointId') || null };
  }
  if (p.startsWith('/monitor/alerts/')) {
    const alertId = decodeURIComponent(p.slice('/monitor/alerts/'.length));
    return { page: 'alert-detail', navKey: 'monitor', alertId };
  }
  if (p === '/registry') return { page: 'registry', navKey: 'registry' };
  if (p === '/rbac') return { page: 'rbac', navKey: 'rbac' };
  if (p === '/vault') return { page: 'vault', navKey: 'vault' };
  if (p === '/monitor') return { page: 'monitor', navKey: 'monitor' };
  if (p === '/console') return { page: 'console', navKey: 'console' };
  return { page: 'dashboard', navKey: 'dashboard' };
}

function pathForPage(key) {
  const item = ALL_NAV_ITEMS.find((i) => i.key === key);
  return item ? item.path : '/';
}

const DEFAULT_SESSION = {
  authenticated: false,
  checked: false,
  fullName: 'Quản trị viên AI',
  email: 'admin@vinacore.vn',
  roles: ['Admin'],
  tenant: 'VinaCore'
};

function AppShell() {
  const [route, setRoute] = useState(() => parseRouteFromLocation(window.location.pathname, window.location.search));
  const activePage = route.page;
  const [sidebarCollapsed, setSidebarCollapsed] = useState(false);
  const [mobileNavOpen, setMobileNavOpen] = useState(false);
  const [navSearch, setNavSearch] = useState('');
  const [openGroups, setOpenGroups] = useState({ overview: true, catalog: true, security: true });
  const [summaryCounts, setSummaryCounts] = useState({ totalApis: null, openAlerts: null, activeKeys: null });
  const [session, setSession] = useState(DEFAULT_SESSION);
  const [accountModalOpen, setAccountModalOpen] = useState(false);
  const [toast, setToast] = useState(null);

  const showToast = useCallback((message, tone = 'info') => {
    setToast({ message, tone });
  }, []);

  useEffect(() => {
    if (!toast) return undefined;
    const t = setTimeout(() => setToast(null), 3800);
    return () => clearTimeout(t);
  }, [toast]);

  const navigatePath = useCallback((nextPath) => {
    const currentFull = `${window.location.pathname}${window.location.search}`;
    if (currentFull !== nextPath) {
      window.history.pushState(null, '', nextPath);
    }
    const [pathname, search] = String(nextPath).split('?');
    setRoute(parseRouteFromLocation(pathname, search ? `?${search}` : ''));
    setMobileNavOpen(false);
  }, []);

  const navigate = useCallback((pageKey) => {
    const nextPath = pathForPage(pageKey);
    navigatePath(nextPath);
  }, [navigatePath]);

  useEffect(() => {
    const onPop = () => setRoute(parseRouteFromLocation(window.location.pathname, window.location.search));
    window.addEventListener('popstate', onPop);
    return () => window.removeEventListener('popstate', onPop);
  }, []);

  useEffect(() => {
    api.getSession()
      .then((data) => {
        if (data && typeof data === 'object') {
          setSession({ ...DEFAULT_SESSION, ...data, checked: true });
        } else {
          setSession({ ...DEFAULT_SESSION, checked: true });
        }
      })
      .catch(() => setSession({ ...DEFAULT_SESSION, checked: true }));
  }, []);

  const handleSummaryLoaded = useCallback((sum) => {
    if (!sum) return;
    setSummaryCounts({
      totalApis: sum.totalApis ?? null,
      openAlerts: sum.openAlerts ?? null,
      activeKeys: sum.activeKeys ?? null
    });
  }, []);

  const handleLogout = async () => {
    try {
      const res = await api.logout();
      if (res?.ssoLogoutUrl) {
        window.location.assign(res.ssoLogoutUrl);
        return;
      }
    } catch (err) {
      console.warn('Đăng xuất phiên làm việc gặp lỗi:', err);
      showToast('Không thể kết nối máy chủ đăng xuất, đã đóng phiên cục bộ.', 'error');
    }
    setSession({ ...DEFAULT_SESSION, authenticated: false, checked: true });
    setAccountModalOpen(false);
    showToast('Đã đăng xuất khỏi phiên làm việc.', 'info');
  };

  const currentNav = ALL_NAV_ITEMS.find((i) => i.key === route.navKey) || ALL_NAV_ITEMS[0];
  const currentCrumbLabel = route.page === 'registry-detail'
    ? `${currentNav.label} / ${route.appCode}`
    : route.page === 'alert-detail'
      ? `${currentNav.label} / Cảnh báo #${route.alertId}`
      : currentNav.label;

  const skyGroups = useMemo(() => (
    NAV_GROUPS.map((g) => ({
      id: g.key,
      label: g.label,
      direct: g.items.length === 1,
      items: g.items.map((item) => {
        let badge = null;
        if (item.key === 'registry' && summaryCounts.totalApis !== null) badge = summaryCounts.totalApis;
        else if (item.key === 'vault' && summaryCounts.activeKeys !== null) badge = summaryCounts.activeKeys;
        else if (item.key === 'monitor' && summaryCounts.openAlerts > 0) badge = summaryCounts.openAlerts;
        return {
          id: item.key,
          label: item.label,
          to: item.path,
          badge
        };
      })
    }))
  ), [summaryCounts]);

  const userDisplay = session.fullName || session.name || session.email || 'Tài khoản';
  const avatarInitial = String(userDisplay).trim().charAt(0).toUpperCase() || 'A';

  return (
    <div className="vsky-shell">
      <VinaRowDetailHost />
      <VinaSkyTopbar
        brandName="MiniCopilotHub"
        brandMark="AI"
        showAppSwitcher={true}
        onBrandClick={() => navigate('dashboard')}
        groups={skyGroups}
        activeKey={route.navKey}
        onNavigate={(it) => navigate(it.id)}
        rightSlot={
          <>
            <VinaNotifBell />
            <VinaLanguageSwitcher />
            <button
              type="button"
              className="ch-account-pill"
              onClick={() => setAccountModalOpen(true)}
              title="Thông tin tài khoản & quyền hạn"
            >
              <span className="ch-account-avatar">{avatarInitial}</span>
              <span className="ch-account-text">{userDisplay}</span>
            </button>
          </>
        }
      />

      <main className="vsky-main">
        {(route.page === 'registry-detail' || route.page === 'alert-detail') && (
          <div className="ch-detail-crumb" aria-label="Vị trí hiện tại">
            <span>{currentNav.groupLabel}</span>
            <span>/</span>
            <strong>{currentCrumbLabel}</strong>
          </div>
        )}
        <div className="vc-main-content ch-fullwidth-content">
          {activePage === 'dashboard' ? (
            <DashboardPage onNavigate={navigate} onToast={showToast} onSummaryLoaded={handleSummaryLoaded} />
          ) : null}
          {activePage === 'registry' ? <RegistryPage onToast={showToast} onNavigatePath={navigatePath} /> : null}
          {activePage === 'registry-detail' ? (
            <AppRegistryDetailPage
              appCode={route.appCode}
              initialEndpointId={route.endpointId}
              onNavigatePath={navigatePath}
              onToast={showToast}
            />
          ) : null}
          {activePage === 'rbac' ? <RbacPage onToast={showToast} /> : null}
          {activePage === 'vault' ? <VaultPage onToast={showToast} /> : null}
          {activePage === 'monitor' ? <MonitorPage onToast={showToast} onNavigatePath={navigatePath} /> : null}
          {activePage === 'alert-detail' ? (
            <AlertDetailPage
              alertId={route.alertId}
              onNavigatePath={navigatePath}
              onToast={showToast}
            />
          ) : null}
          {activePage === 'console' ? <ConsolePage session={session} onToast={showToast} /> : null}
        </div>
      </main>

      {/* Account Info Modal */}
      <Modal
        open={accountModalOpen}
        title="Thông tin Tài khoản & Phiên quản trị"
        onClose={() => setAccountModalOpen(false)}
        width={460}
        footer={
          <>
            {!session.authenticated ? (
              <a
                href={`/api/auth/sso/login?returnTo=${encodeURIComponent(window.location.pathname)}`}
                className="ch-btn ch-btn-primary"
                style={{ textDecoration: 'none' }}
              >
                Đăng nhập tập trung MiniSSO
              </a>
            ) : (
              <button type="button" className="ch-btn ch-btn-danger" onClick={handleLogout}>
                <LogOutIcon size={14} />
                <span>Đăng xuất</span>
              </button>
            )}
            <button type="button" className="ch-btn" onClick={() => setAccountModalOpen(false)}>Đóng</button>
          </>
        }
      >
        <div className="ch-kv-list">
          <div className="ch-kv-row"><span className="ch-kv-key">Họ và tên</span><span className="ch-kv-val">{userDisplay}</span></div>
          <div className="ch-kv-row"><span className="ch-kv-key">Email</span><span className="ch-kv-val">{session.email || '—'}</span></div>
          <div className="ch-kv-row"><span className="ch-kv-key">Vai trò</span><span className="ch-kv-val">{(session.roles || []).join(', ') || 'Admin'}</span></div>
          <div className="ch-kv-row"><span className="ch-kv-key">Đơn vị</span><span className="ch-kv-val">{session.tenant || 'VinaCore'}</span></div>
          <div className="ch-kv-row">
            <span className="ch-kv-key">Trạng thái phiên</span>
            <span className="ch-kv-val">
              {session.authenticated ? (
                <span className="ch-badge ch-badge-green">Đã xác thực MiniSSO</span>
              ) : (
                <span className="ch-badge ch-badge-amber">Phiên quản trị cục bộ</span>
              )}
            </span>
          </div>
        </div>
      </Modal>

      {/* Global VinaCopilotDrawer accessible on non-console tabs via Alt+C */}
      {activePage !== 'console' ? (
        <VinaCopilotDrawer
          key={`${session?.email || 'admin'}-${(session?.roles || ['Admin']).join(',')}`}
          botName="CopilotHub AI"
          ssoLoginUrl="/api/auth/sso/login"
          roleLabel={(session?.roles && session.roles.join(', ')) || 'Admin'}
          suggestedPrompts={[
            'Tra cứu tác dụng các API quản lý người dùng & phân quyền',
            'Giám sát hành vi người dùng hôm nay: ai bị chặn 403 hoặc có rủi ro cao?',
            'Phân quyền Manager trên MiniDMS cho staff@vinacore.vn',
            'Khóa tạm thời quyền Chatbot của tài khoản nghi vấn',
            'Liệt kê toàn bộ API tài khoản tôi được phép gọi'
          ]}
          onActionConfirmed={() => {
            showToast('CopilotHub AI đã xác nhận thực thi lệnh quản trị.', 'success');
          }}
        />
      ) : null}

      {toast ? (
        <div className={`ch-toast ${toast.tone || ''}`} role="status">
          {toast.message}
        </div>
      ) : null}
    </div>
  );
}

export default function App() {
  const isMcpShareChat = typeof window !== 'undefined' && window.location.pathname.startsWith('/mcp-chat');
  if (isMcpShareChat) {
    return (
      <VinaI18nProvider>
        <McpShareChatPage />
      </VinaI18nProvider>
    );
  }
  return (
    <VinaI18nProvider>
      <AppShell />
    </VinaI18nProvider>
  );
}
