export const apiBaseUrl = process.env.API_URL;
export const accessTokenMaxAge: number =
  Number(process.env.ACCESS_TOKEN_MAX_AGE) || 60 * 60 * 24;
// Shared with the API (ClientIp:ForwardSecret). With it, login and registration pass on
// the visitor's address, so the API's per-address limits apply to each visitor and not to
// this server as a whole.
export const clientIpForwardSecret = process.env.CLIENT_IP_FORWARD_SECRET;
