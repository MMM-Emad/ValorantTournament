import { api } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import type { FeedbackListResponse } from '../types'

export type FeedbackInput = {
  name: string
  email: string
  message: string
  website: string
}

export async function sendFeedback(input: FeedbackInput) {
  const { data } = await api.post<ApiEnvelope<null>>('/api/feedback', input)
  return data
}

export function feedbackQuery(page: number, pageSize: number) {
  return {
    queryKey: ['feedback', page, pageSize] as const,
    queryFn: async () => {
      const { data } = await api.get<ApiEnvelope<FeedbackListResponse>>('/api/feedback', {
        params: { page, pageSize },
      })
      return data.data
    },
  }
}
