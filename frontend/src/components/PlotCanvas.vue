<script setup>
import { onBeforeUnmount, onMounted, ref, watch } from 'vue'

const props = defineProps({
  values: { type: Array, default: () => [] },
  minimum: { type: Array, default: () => [] },
  maximum: { type: Array, default: () => [] },
  xStart: { type: Number, default: 0 },
  xStep: { type: Number, default: 1 },
  yMin: { type: Number, default: -1 },
  yMax: { type: Number, default: 1 },
  unit: { type: String, default: '' },
  color: { type: String, default: '#0d847b' }
})

const canvas = ref(null)
let observer

function draw() {
  const element = canvas.value
  if (!element) return
  const width = element.clientWidth
  const height = element.clientHeight
  if (!width || !height) return

  const ratio = window.devicePixelRatio || 1
  element.width = Math.round(width * ratio)
  element.height = Math.round(height * ratio)
  const ctx = element.getContext('2d')
  ctx.setTransform(ratio, 0, 0, ratio, 0, 0)
  ctx.clearRect(0, 0, width, height)

  const left = 55
  const top = 14
  const right = width - 18
  const bottom = height - 35
  const plotWidth = right - left
  const plotHeight = bottom - top
  const count = props.values.length || props.minimum.length
  const xEnd = props.xStart + Math.max(0, count - 1) * props.xStep

  ctx.font = '11px system-ui, sans-serif'
  ctx.lineWidth = 1
  ctx.strokeStyle = '#e5eaf0'
  ctx.fillStyle = '#64748b'
  for (let tick = 0; tick <= 4; tick++) {
    const x = left + plotWidth * tick / 4
    const y = bottom - plotHeight * tick / 4
    ctx.beginPath()
    ctx.moveTo(x, top)
    ctx.lineTo(x, bottom)
    ctx.moveTo(left, y)
    ctx.lineTo(right, y)
    ctx.stroke()
    const xValue = props.xStart + (xEnd - props.xStart) * tick / 4
    const yValue = props.yMin + (props.yMax - props.yMin) * tick / 4
    ctx.textAlign = 'center'
    ctx.fillText(xValue.toFixed(1), x, bottom + 16)
    ctx.textAlign = 'right'
    ctx.fillText(yValue.toFixed(1), left - 7, y + 4)
  }
  ctx.textAlign = 'center'
  ctx.fillText(props.unit, (left + right) / 2, height - 4)

  if (!count) {
    ctx.fillStyle = '#93a3b5'
    ctx.fillText('Нажмите «Старт»', (left + right) / 2, (top + bottom) / 2)
    return
  }

  const yAt = value => bottom - (value - props.yMin) * plotHeight / (props.yMax - props.yMin)
  ctx.save()
  ctx.beginPath()
  ctx.rect(left, top, plotWidth, plotHeight)
  ctx.clip()
  ctx.strokeStyle = props.color
  ctx.lineWidth = 1.4

  if (props.minimum.length) {
    ctx.beginPath()
    props.minimum.forEach((low, index) => {
      const x = left + plotWidth * index / Math.max(1, count - 1)
      ctx.moveTo(x, yAt(low))
      ctx.lineTo(x, yAt(props.maximum[index]))
    })
    ctx.stroke()
  } else {
    ctx.beginPath()
    props.values.forEach((value, index) => {
      const x = left + plotWidth * index / Math.max(1, count - 1)
      if (index === 0) ctx.moveTo(x, yAt(value))
      else ctx.lineTo(x, yAt(value))
    })
    ctx.stroke()
  }
  ctx.restore()
}

onMounted(() => {
  observer = new ResizeObserver(draw)
  observer.observe(canvas.value)
  draw()
})
onBeforeUnmount(() => observer?.disconnect())
watch(() => [props.values, props.minimum, props.maximum, props.xStart,
  props.xStep, props.yMin, props.yMax], draw)
</script>

<template>
  <canvas ref="canvas" class="plot-canvas" role="img" aria-label="График сигнала"></canvas>
</template>
