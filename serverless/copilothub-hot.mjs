import { createHotEdgeAppHandler } from '../../_platform/vercel-edge/hotEdgeKit.mjs';

export const createCopilotHubHandler = createHotEdgeAppHandler({
  appCode: 'minicopilothub',
  renderOrigin: 'https://minicopilothub.onrender.com',
  cachePaths: [
    { test: /^\/api\/v1\/(apps|citations|roles|dashboard|providers)/i, ttlSec: 30 },
  ],
  evictKeys: ['minicopilothub:get:/api/v1/apps', 'minicopilothub:get:/api/v1/dashboard'],
});

export default createCopilotHubHandler();
