import { mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'

import StatusBadge from './StatusBadge.vue'

describe('StatusBadge', () => {
  it('always renders the status as text, not colour alone', () => {
    const wrapper = mount(StatusBadge, { props: { status: 'Paused' } })
    expect(wrapper.text()).toContain('Paused')
  })

  it('uses the warning tone for a paused campaign', () => {
    const wrapper = mount(StatusBadge, { props: { status: 'Paused' } })
    expect(wrapper.html()).toContain('text-warn')
  })

  it('uses the danger tone for a failed event', () => {
    const wrapper = mount(StatusBadge, { props: { status: 'Failed' } })
    expect(wrapper.html()).toContain('text-danger')
  })
})
