
import { isAxiosError } from 'axios'
import { http } from './http'

function saveDocument(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')

  link.href = url
  link.download = fileName

  document.body.appendChild(link)
  link.click()
  link.remove()

  window.setTimeout(() => {
    URL.revokeObjectURL(url)
  }, 1000)
}

export async function downloadParticipationDocument(
  applicationId: number,
) {
  const { data } = await http.get<Blob>(
    `/applications/${applicationId}/document`,
    {
      responseType: 'blob',
    },
  )

  saveDocument(
    data,
    `Заявление_о_вступлении_${applicationId}.docx`,
  )
}

export async function downloadExclusionDocument(
  requestId: number,
) {
  const { data } = await http.get<Blob>(
    `/me/project/leave-requests/${requestId}/document`,
    {
      responseType: 'blob',
    },
  )

  saveDocument(
    data,
    `Заявление_об_исключении_${requestId}.docx`,
  )
}

export async function downloadTransferDocument(
  targetProjectId: number,
  reason: string,
) {
  const { data } = await http.post<Blob>(
    '/me/project/transfer-document',
    {
      targetProjectId,
      reason,
    },
    {
      responseType: 'blob',
    },
  )

  saveDocument(data, 'Заявление_о_переводе.docx')
}

const errorMessages: Record<string, string> = {
  APPLICATION_NOT_FOUND:
    'Заявка не найдена.',

  APPLICATION_ACCESS_DENIED:
    'Нет доступа к заявлению.',

  LEAVE_REQUEST_NOT_FOUND:
    'Заявка на выход не найдена.',

  LEAVE_REQUEST_ACCESS_DENIED:
    'Нет доступа к заявлению.',

  ACTIVE_MEMBERSHIP_REQUIRED:
    'Вы не являетесь активным участником проекта.',

  SAME_TRANSFER_PROJECT:
    'Нельзя выбрать текущий проект.',

  INVALID_TARGET_PROJECT_ID:
    'Выберите корректный проект.',

  SOURCE_PROJECT_NOT_FOUND:
    'Текущий проект не найден.',

  TARGET_PROJECT_NOT_FOUND:
    'Выбранный проект недоступен.',

  TRANSFER_REASON_REQUIRED:
    'Укажите причину перевода.',

  TRANSFER_REASON_TOO_LONG:
    'Причина перевода не должна превышать 300 символов.',
}

export async function getDocumentError(
  error: unknown,
): Promise<string> {
  if (isAxiosError(error)) {
    const status = error.response?.status
    let data = error.response?.data

    if (data instanceof Blob) {
      try {
        data = JSON.parse(await data.text())
      } catch {
        data = null
      }
    }

    const code = data?.code

    if (typeof code === 'string' && errorMessages[code]) {
      return errorMessages[code]
    }

    if (status === 401) {
      return 'Необходимо повторно авторизоваться.'
    }

    if (status === 403) {
      return 'Нет доступа к документу.'
    }

    if (status === 404) {
      return 'Данные для заявления не найдены.'
    }
  }

  return 'Не удалось сформировать заявление. Попробуйте ещё раз.'
}
