import { adminRequest } from '@/features/admin/session';
import { optionalCustomerRequest } from '@/features/auth/session';
import { apiRequest } from '@/shared/api/http';

import type {
  AssistantConversation,
  AssistantMessageRequest,
  AssistantReply,
  AssistantStatus,
  AssistantUsage,
} from './types';

export const assistantApi = {
  status: (signal?: AbortSignal) =>
    apiRequest<AssistantStatus>('/api/assistant/status', { signal }),

  /** With the customer's token when signed in: Efendi then knows their level and library. */
  send: (body: AssistantMessageRequest, signal?: AbortSignal) =>
    optionalCustomerRequest<AssistantReply>('/api/assistant/messages', {
      method: 'POST',
      body,
      signal,
    }),

  conversation: (id: string, signal?: AbortSignal) =>
    optionalCustomerRequest<AssistantConversation>(
      `/api/assistant/conversations/${encodeURIComponent(id)}`,
      { signal },
    ),

  usage: (year: number, month: number) =>
    adminRequest<AssistantUsage>('/api/admin/assistant/usage', { query: { year, month } }),
};
