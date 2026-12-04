<template>
  <div ref="el" class="trend-chart"></div>
</template>

<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref, watch } from 'vue'
import * as echarts from 'echarts/core'
import { LineChart } from 'echarts/charts'
import { GridComponent, LegendComponent, TooltipComponent } from 'echarts/components'
import { CanvasRenderer } from 'echarts/renderers'
import type { TrendPoint } from '@/api/types'

echarts.use([LineChart, GridComponent, LegendComponent, TooltipComponent, CanvasRenderer])

const props = defineProps<{ data: TrendPoint[] }>()

const el = ref<HTMLDivElement>()
let chart: echarts.ECharts | null = null
let observer: ResizeObserver | null = null

function render(): void {
  if (!chart) return
  const axisColor = '#8b95a7'
  const lineSeries = (name: string, color: string, values: number[]) => ({
    name,
    type: 'line' as const,
    smooth: true,
    showSymbol: values.length <= 14,
    symbolSize: 6,
    lineStyle: { width: 2, color },
    itemStyle: { color },
    areaStyle: { color, opacity: 0.08 },
    data: values,
  })

  chart.setOption(
    {
      backgroundColor: 'transparent',
      tooltip: {
        trigger: 'axis',
        backgroundColor: '#1b212c',
        borderColor: '#2c3442',
        textStyle: { color: '#e5eaf3' },
      },
      legend: { top: 0, textStyle: { color: axisColor } },
      grid: { left: 8, right: 16, top: 36, bottom: 4, containLabel: true },
      xAxis: {
        type: 'category',
        boundaryGap: false,
        data: props.data.map((p) => p.date.slice(5)),
        axisLine: { lineStyle: { color: '#2c3442' } },
        axisLabel: { color: axisColor },
      },
      yAxis: {
        type: 'value',
        minInterval: 1,
        axisLabel: { color: axisColor },
        splitLine: { lineStyle: { color: '#212835' } },
      },
      series: [
        lineSeries('注册数', '#4c8dff', props.data.map((p) => p.registrations)),
        lineSeries('登录次数', '#67c23a', props.data.map((p) => p.logins)),
        lineSeries('活跃玩家', '#e6a23c', props.data.map((p) => p.activePlayers)),
      ],
    },
    true,
  )
}

onMounted(() => {
  if (!el.value) return
  chart = echarts.init(el.value)
  render()
  observer = new ResizeObserver(() => chart?.resize())
  observer.observe(el.value)
})

watch(() => props.data, render, { deep: true })

onBeforeUnmount(() => {
  observer?.disconnect()
  chart?.dispose()
  chart = null
})
</script>

<style scoped>
.trend-chart {
  width: 100%;
  height: 300px;
}
</style>
