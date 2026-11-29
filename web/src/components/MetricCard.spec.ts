import { mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'

import MetricCard from './MetricCard.vue'

describe('MetricCard', () => {
  it('shows the figure and the change', () => {
    const wrapper = mount(MetricCard, {
      props: { label: 'Spend', value: '₹1,20,000', change: 12.5 },
    })
    expect(wrapper.text()).toContain('Spend')
    expect(wrapper.text()).toContain('₹1,20,000')
    expect(wrapper.text()).toContain('+12.5%')
  })

  it('does not show a change when the previous value was zero', () => {
    const wrapper = mount(MetricCard, {
      props: { label: 'Revenue', value: '₹0', change: null },
    })
    expect(wrapper.text()).not.toContain('previous period')
  })
})
