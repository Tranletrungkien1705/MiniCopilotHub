import React from 'react';

const base = (size = 17) => ({
  width: size,
  height: size,
  viewBox: '0 0 24 24',
  fill: 'none',
  stroke: 'currentColor',
  strokeWidth: 1.85,
  strokeLinecap: 'round',
  strokeLinejoin: 'round',
  'aria-hidden': true
});

export const MenuIcon = ({ size = 18 }) => (
  <svg {...base(size)}><line x1="4" x2="20" y1="12" y2="12" /><line x1="4" x2="20" y1="6" y2="6" /><line x1="4" x2="20" y1="18" y2="18" /></svg>
);

export const CloseIcon = ({ size = 18 }) => (
  <svg {...base(size)}><path d="M18 6 6 18" /><path d="m6 6 12 12" /></svg>
);

export const PanelLeftCloseIcon = ({ size = 18 }) => (
  <svg {...base(size)}><rect width="18" height="18" x="3" y="3" rx="2" /><path d="M9 3v18" /><path d="m16 15-3-3 3-3" /></svg>
);

export const PanelLeftOpenIcon = ({ size = 18 }) => (
  <svg {...base(size)}><rect width="18" height="18" x="3" y="3" rx="2" /><path d="M9 3v18" /><path d="m14 9 3 3-3 3" /></svg>
);

export const ChevronDownIcon = ({ size = 15 }) => (
  <svg {...base(size)}><path d="m6 9 6 6 6-6" /></svg>
);

export const ChevronRightIcon = ({ size = 15 }) => (
  <svg {...base(size)}><path d="m9 18 6-6-6-6" /></svg>
);

export const DashboardIcon = ({ size = 17 }) => (
  <svg {...base(size)}><rect width="7" height="9" x="3" y="3" rx="1" /><rect width="7" height="5" x="14" y="3" rx="1" /><rect width="7" height="9" x="14" y="12" rx="1" /><rect width="7" height="5" x="3" y="16" rx="1" /></svg>
);

export const ApiBookIcon = ({ size = 17 }) => (
  <svg {...base(size)}><path d="M4 19.5v-15A2.5 2.5 0 0 1 6.5 2H20v20H6.5a2.5 2.5 0 0 1 0-5H20" /><path d="M8 7h8" /><path d="M8 11h6" /></svg>
);

export const ShieldUsersIcon = ({ size = 17 }) => (
  <svg {...base(size)}><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z" /><path d="m9 12 2 2 4-4" /></svg>
);

export const KeyVaultIcon = ({ size = 17 }) => (
  <svg {...base(size)}><circle cx="7.5" cy="15.5" r="5.5" /><path d="m21 2-9.6 9.6" /><path d="m15.5 7.5 3 3L22 7l-3-3" /></svg>
);

export const ActivityRadarIcon = ({ size = 17 }) => (
  <svg {...base(size)}><path d="M22 12h-4l-3 9L9 3l-3 9H2" /></svg>
);

export const BotConsoleIcon = ({ size = 17 }) => (
  <svg {...base(size)}><rect width="18" height="12" x="3" y="8" rx="2" /><path d="M12 8V4H8" /><path d="M2 14h2" /><path d="M20 14h2" /><path d="M15 13v2" /><path d="M9 13v2" /></svg>
);

export const SearchIcon = ({ size = 15 }) => (
  <svg {...base(size)}><circle cx="11" cy="11" r="8" /><path d="m21 21-4.3-4.3" /></svg>
);

export const SyncIcon = ({ size = 15 }) => (
  <svg {...base(size)}><path d="M21 12a9 9 0 0 0-9-9 9.75 9.75 0 0 0-6.74 2.74L3 8" /><path d="M3 3v5h5" /><path d="M3 12a9 9 0 0 0 9 9 9.75 9.75 0 0 0 6.74-2.74L21 16" /><path d="M16 16h5v5" /></svg>
);

export const PlusIcon = ({ size = 15 }) => (
  <svg {...base(size)}><path d="M5 12h14" /><path d="M12 5v14" /></svg>
);

export const AlertTriangleIcon = ({ size = 16 }) => (
  <svg {...base(size)}><path d="m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3Z" /><path d="M12 9v4" /><path d="M12 17h.01" /></svg>
);

export const EyeIcon = ({ size = 15 }) => (
  <svg {...base(size)}><path d="M2 12s3-7 10-7 10 7 10 7-3 7-10 7-10-7-10-7Z" /><circle cx="12" cy="12" r="3" /></svg>
);

export const EyeOffIcon = ({ size = 15 }) => (
  <svg {...base(size)}><path d="M9.88 9.88a3 3 0 1 0 4.24 4.24" /><path d="M10.73 5.08A10.43 10.43 0 0 1 12 5c7 0 10 7 10 7a13.16 13.16 0 0 1-1.67 2.68" /><path d="M6.61 6.61A13.526 13.526 0 0 0 2 12s3 7 10 7a9.74 9.74 0 0 0 5.39-1.61" /><line x1="2" x2="22" y1="2" y2="22" /></svg>
);

export const FilePdfIcon = ({ size = 15 }) => (
  <svg {...base(size)}><path d="M14.5 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7.5L14.5 2z" /><polyline points="14 2 14 8 20 8" /><path d="M9 15h6" /><path d="M9 11h3" /></svg>
);

export const FileExcelIcon = ({ size = 15 }) => (
  <svg {...base(size)}><path d="M14.5 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7.5L14.5 2z" /><polyline points="14 2 14 8 20 8" /><path d="m10 13 4 4" /><path d="m14 13-4 4" /></svg>
);

export const SendIcon = ({ size = 15 }) => (
  <svg {...base(size)}><path d="m22 2-7 20-4-9-9-4Z" /><path d="M22 2 11 13" /></svg>
);

export const LockIcon = ({ size = 15 }) => (
  <svg {...base(size)}><rect width="18" height="11" x="3" y="11" rx="2" ry="2" /><path d="M7 11V7a5 5 0 0 1 10 0v4" /></svg>
);

export const CheckCircleIcon = ({ size = 15 }) => (
  <svg {...base(size)}><path d="M22 11.08V12a10 10 0 1 1-5.93-9.14" /><polyline points="22 4 12 14.01 9 11.01" /></svg>
);

export const SparklesIcon = ({ size = 16 }) => (
  <svg {...base(size)}><path d="m12 3-1.9 5.8a2 2 0 0 1-1.3 1.3L3 12l5.8 1.9a2 2 0 0 1 1.3 1.3L12 21l1.9-5.8a2 2 0 0 1 1.3-1.3L21 12l-5.8-1.9a2 2 0 0 1-1.3-1.3L12 3Z" /></svg>
);

export const LogOutIcon = ({ size = 15 }) => (
  <svg {...base(size)}><path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4" /><polyline points="16 17 21 12 16 7" /><line x1="21" x2="9" y1="12" y2="12" /></svg>
);

export const LinkIcon = ({ size = 15 }) => (
  <svg {...base(size)}><path d="M10 13a5 5 0 0 0 7.54.54l3-3a5 5 0 0 0-7.07-7.07l-1.72 1.71" /><path d="M14 11a5 5 0 0 0-7.54-.54l-3 3a5 5 0 0 0 7.07 7.07l1.71-1.71" /></svg>
);

export const CopyIcon = ({ size = 15 }) => (
  <svg {...base(size)}><rect width="14" height="14" x="8" y="8" rx="2" ry="2" /><path d="M4 16c-1.1 0-2-.9-2-2V4c0-1.1.9-2 2-2h10c1.1 0 2 .9 2 2" /></svg>
);

export const ExternalLinkIcon = ({ size = 15 }) => (
  <svg {...base(size)}><path d="M15 3h6v6" /><path d="M10 14 21 3" /><path d="M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6" /></svg>
);

export const ClockIcon = ({ size = 15 }) => (
  <svg {...base(size)}><circle cx="12" cy="12" r="10" /><polyline points="12 6 12 12 16 14" /></svg>
);

export const TerminalIcon = ({ size = 15 }) => (
  <svg {...base(size)}><polyline points="4 17 10 11 4 5" /><line x1="12" x2="20" y1="19" y2="19" /></svg>
);
