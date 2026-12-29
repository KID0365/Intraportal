import { inject, onBeforeUnmount, provide, shallowRef, type InjectionKey } from 'vue'

export interface Confirmation {
  kind: 'change' | 'credential' | 'delete' | 'discard'
  title: string
  subject?: string
  detail?: string
  message: string
  action: string
}

type Ask = (question: Confirmation) => Promise<boolean>
const key: InjectionKey<Ask> = Symbol('confirm')
export const useConfirm = () => inject(key)!

export function provideConfirmation() {
  const question = shallowRef<Confirmation>()
  let resolve: ((accepted: boolean) => void) | undefined
  const ask: Ask = options => {
    // A second click must never queue another destructive action.
    if (resolve) return Promise.resolve(false)
    return new Promise<boolean>(done => {
      resolve = done
      question.value = options
    })
  }
  function answer(accepted: boolean) {
    const done = resolve
    resolve = undefined
    question.value = undefined
    done?.(accepted)
  }
  provide(key, ask)
  onBeforeUnmount(() => answer(false))
  return { question, ask, answer }
}

export function discardChanges(subject: string): Confirmation {
  return {
    kind: 'discard', title: '放弃未保存的更改？', subject,
    message: '放弃后，本次编辑的内容将丢失。', action: '放弃更改',
  }
}
