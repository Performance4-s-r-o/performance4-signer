export type SignerErrorCode =
  | "NOT_AVAILABLE" | "CANCELLED" | "ORIGIN_DENIED" | "BUSY" | "SESSION_EXPIRED" | "DATA_REJECTED"
  | "PIN_FAILED" | "CERT_UNAVAILABLE" | "ALGORITHM_UNSUPPORTED" | "SIGN_FAILED" | "BAD_REQUEST"

export class SignerError extends Error {
  constructor(code: SignerErrorCode)
  code: SignerErrorCode
}

export interface SignerSession {
  certificatePem: string
  label: string
  sign(hashToSign: string): Promise<string>
  close(): Promise<void>
}

export interface SignerApp {
  state: "ready" | "outdated" | "denied" | "blocked" | "no-app" | "unsupported"
  version?: string
}

export const DOWNLOAD_URL: string
export function detect(): Promise<SignerApp>
export function openApp(): Promise<SignerApp>

export function openSession(documents: string[]): Promise<SignerSession>
