<script setup>
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'

const props = defineProps({
  values: { type: Array, default: () => [] },
  minimum: { type: Array, default: () => [] },
  maximum: { type: Array, default: () => [] },
  xStart: { type: Number, default: 0 },
  xStep: { type: Number, default: 1 },
  domainStart: { type: Number, default: null },
  domainEnd: { type: Number, default: null },
  yMin: { type: Number, default: -1 },
  yMax: { type: Number, default: 1 },
  unit: { type: String, default: '' },
  color: { type: String, default: '#0d847b' }
})
const emit = defineEmits(['view-change'])

const canvas = ref(null)
const count = computed(() => props.values.length || props.minimum.length)
const zoom = ref(1)
const viewStart = ref(0)
let observer
let dragX = null
let dragStart = 0
const left = 55
const rightPadding = 18

function visibleRange() {
  return 1 / zoom.value
}

function clampStart(start, range = visibleRange()) {
  return Math.max(0, Math.min(start, 1 - range))
}

function notifyView() {
  emit('view-change', { start: viewStart.value, end: Math.min(1, viewStart.value + visibleRange()) })
}

function changeZoom(factor, position = 0.5) {
  if (count.value < 2) return
  const nextZoom = Math.max(1, Math.min(32, zoom.value * factor))
  const anchor = clampStart(viewStart.value) + position * visibleRange()
  const nextRange = 1 / nextZoom
  viewStart.value = clampStart(anchor - position * nextRange, nextRange)
  zoom.value = nextZoom
  notifyView()
}

function resetZoom() {
  zoom.value = 1
  viewStart.value = 0
  notifyView()
}

function onWheel(event) {
  if (count.value < 2) return
  event.preventDefault()
  const rect = canvas.value.getBoundingClientRect()
  const position = Math.max(0, Math.min(1,
    (event.clientX - rect.left - left) / (rect.width - left - rightPadding)))
  changeZoom(event.deltaY < 0 ? 1.5 : 1 / 1.5, position)
}

function startDrag(event) {
  if (zoom.value === 1) return
  dragX = event.clientX
  dragStart = clampStart(viewStart.value)
  canvas.value.setPointerCapture(event.pointerId)
}

function moveDrag(event) {
  if (dragX === null) return
  const plotWidth = canvas.value.clientWidth - left - rightPadding
  viewStart.value = clampStart(dragStart + (dragX - event.clientX) * visibleRange() / plotWidth)
  notifyView()
}

function stopDrag() {
  dragX = null
}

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

  const top = 14
  const right = width - rightPadding
  const bottom = height - 35
  const plotWidth = right - left
  const plotHeight = bottom - top
  const points = count.value
  const range = visibleRange()
  const start = clampStart(viewStart.value, range)
  const domainStart = props.domainStart ?? props.xStart
  const domainEnd = props.domainEnd ?? props.xStart + Math.max(0, points - 1) * props.xStep
  const domainWidth = Math.max(1e-12, domainEnd - domainStart)
  const xStart = domainStart + start * domainWidth
  const xEnd = xStart + range * domainWidth
  const xDigits = xEnd - xStart < 1 ? 3 : xEnd - xStart < 10 ? 2 : 1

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
    const xValue = xStart + (xEnd - xStart) * tick / 4
    const yValue = props.yMin + (props.yMax - props.yMin) * tick / 4
    ctx.textAlign = 'center'
    ctx.fillText(xValue.toFixed(xDigits), x, bottom + 16)
    ctx.textAlign = 'right'
    ctx.fillText(yValue.toFixed(1), left - 7, y + 4)
  }
  ctx.textAlign = 'center'
  ctx.fillText(props.unit, (left + right) / 2, height - 4)

  if (!points) {
    ctx.fillStyle = '#93a3b5'
    ctx.fillText('Нажмите «Старт»', (left + right) / 2, (top + bottom) / 2)
    return
  }

  const yAt = value => bottom - (value - props.yMin) * plotHeight / (props.yMax - props.yMin)
  const xAt = index => left + plotWidth *
    (props.xStart + index * props.xStep - xStart) / (xEnd - xStart)
  ctx.save()
  ctx.beginPath()
  ctx.rect(left, top, plotWidth, plotHeight)
  ctx.clip()
  ctx.strokeStyle = props.color
  ctx.lineWidth = 1.4

  if (props.minimum.length) {
    ctx.beginPath()
    props.minimum.forEach((low, index) => {
      const x = xAt(index)
      ctx.moveTo(x, yAt(low))
      ctx.lineTo(x, yAt(props.maximum[index]))
    })
    ctx.stroke()
  } else {
    ctx.beginPath()
    props.values.forEach((value, index) => {
      const x = xAt(index)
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
  props.xStep, props.domainStart, props.domainEnd, props.yMin, props.yMax,
  zoom.value, viewStart.value], draw)
</script>

<template>
  <div class="plot-widget">
    <div class="plot-controls" aria-label="Масштаб графика по горизонтали">
      <button type="button" aria-label="Уменьшить масштаб" title="Уменьшить масштаб" :disabled="zoom === 1" @click="changeZoom(0.5)">−</button>
      <span>{{ zoom.toFixed(1) }}×</span>
      <button type="button" aria-label="Увеличить масштаб" title="Увеличить масштаб" :disabled="count < 2 || zoom === 32" @click="changeZoom(2)">+</button>
      <button type="button" title="Сбросить масштаб" :disabled="zoom === 1" @click="resetZoom">Сброс</button>
    </div>
    <canvas ref="canvas" class="plot-canvas" role="img" aria-label="График сигнала"
      @wheel="onWheel" @pointerdown="startDrag" @pointermove="moveDrag"
      @pointerup="stopDrag" @pointercancel="stopDrag" @dblclick="resetZoom"></canvas>
  </div>
</template>
