import type { BookSummary } from '@/features/catalog/types';

/** GET /api/assistant/status. */
export interface AssistantStatus {
  available: boolean;
  reason: 'Disabled' | 'BudgetExhausted' | null;
}

/** Every one answers 200 with a ready `reply` in the customer's language. */
export type AssistantReplyStatus =
  'Answered' | 'BudgetExhausted' | 'DailyLimitReached' | 'ConversationFull' | 'Unavailable';

export interface AssistantMessageRequest {
  /** null for the first message; then the id the server returned. */
  conversationId: string | null;
  /** 1–1000 characters. */
  message: string;
  language: 'ar' | 'en' | 'tr';
  /** The book page the question was asked from, else null. */
  contextBookId: number | null;
}

/** POST /api/assistant/messages → 200. */
export interface AssistantReply {
  /** null only when a refusal came before a conversation existed. */
  conversationId: string | null;
  status: AssistantReplyStatus;
  /** Plain text with new lines; book titles in «». Never HTML or Markdown. */
  reply: string;
  /** 0–6 cards from the database, in order, with live price and stock. */
  books: BookSummary[];
  remainingMessages: number;
}

/** GET /api/assistant/conversations/{id}: to restore the chat after a reload. */
export interface AssistantConversation {
  conversationId: string;
  language: string;
  remainingMessages: number;
  messages: {
    role: 'user' | 'assistant';
    text: string;
    /** Current price and stock, not those at the time of the answer. */
    books: BookSummary[];
    createdAtUtc: string;
  }[];
}

/** GET /api/admin/assistant/usage: Claude's bill in USD, not store sales. */
export interface AssistantUsage {
  month: string;
  spentUsd: number;
  budgetUsd: number;
  remainingUsd: number;
  conversations: number;
  questions: number;
  averageCostPerQuestionUsd: number;
  inputTokens: number;
  outputTokens: number;
  cacheReadTokens: number;
  cacheWriteTokens: number;
}
