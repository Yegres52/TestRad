<script setup>
import { computed, onBeforeUnmount, reactive, ref } from 'vue'
import PlotCanvas from './components/PlotCanvas.vue'

const parameters = reactive({
  carrierMHz: 1,
  modulatingKHz: 1,
  modulationAmplitude: 0.5,
  noisePower: 0.01,
  sampleCount: 32768
})
const sampleCounts = Array.from({ length: 18 }, (_, index) => 2 ** (index + 15))
const spectrumView = ref({ start: 0, end: 1 })
const data = ref(null)
const running = ref(false)
const error = ref('')
const cycles = ref(0)
const totalTime = ref(0)
const maxTime = ref(0)
let timer
let controller
let runId = 0

const averageTime = computed(() => cycles.value ? totalTime.value / cycles.value : 0)
const durationSeconds = computed(() => parameters.sampleCount / 10_000_000)
const modulationRange = computed(() => Math.max(1, parameters.modulationAmplitude * 1.2))
const resultRange = computed(() => 1.2 + parameters.modulationAmplitude +
  4 * Math.sqrt(parameters.noisePower))

function setSpectrumView(view) {
  spectrumView.value = view
}

async function calculate(id) {
  controller = new AbortController()
  try {
    const body = JSON.stringify({
      batchId: crypto.randomUUID(),
      carrierHz: parameters.carrierMHz * 1_000_000,
      modulatingHz: parameters.modulatingKHz * 1_000,
      modulationAmplitude: parameters.modulationAmplitude,
      noisePower: parameters.noisePower,
      sampleCount: parameters.sampleCount,
      noiseSeed: Math.floor(Math.random() * 2_147_483_647),
      spectrumView: spectrumView.value
    })
    const names = ['modulating', 'carrier', 'result', 'spectrum']
    const parts = await Promise.all(names.map(async name => {
      const response = await fetch(`/api/calculate/${name}`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body,
        signal: controller.signal
      })
      const result = await response.json()
      if (!response.ok) throw new Error(result.error || 'Ошибка расчета')
      return result
    }))
    if (id !== runId) return
    data.value = {
      modulating: parts[0].plot,
      carrier: parts[1].plot,
      result: parts[2].plot,
      spectrum: parts[3].plot,
      spectrumSampleCount: parts[3].spectrumSampleCount,
      memoryBytes: parts.reduce((sum, part) => sum + part.memoryBytes, 0)
    }
    const computeMilliseconds = parts.reduce((sum, part) => sum + part.computeMilliseconds, 0)
    cycles.value++
    totalTime.value += computeMilliseconds
    maxTime.value = Math.max(maxTime.value, computeMilliseconds)
    error.value = ''
  } catch (cause) {
    if (cause.name !== 'AbortError' && id === runId) {
      error.value = cause.message || 'Сервер недоступен'
    }
  } finally {
    if (running.value && id === runId) timer = setTimeout(() => calculate(id), 250)
  }
}

function start() {
  if (running.value) return
  runId++
  cycles.value = 0
  totalTime.value = 0
  maxTime.value = 0
  error.value = ''
  running.value = true
  calculate(runId)
}

function stop() {
  running.value = false
  runId++
  clearTimeout(timer)
  controller?.abort()
}

onBeforeUnmount(stop)
</script>

<template>
  <main class="app-shell">
    <section class="control-panel" aria-label="Параметры сигнала">
      <div class="control-grid">
        <label>
          <span>Несущая частота <small>МГц</small></span>
          <input v-model.number="parameters.carrierMHz" type="number" min="0.1" max="3" step="0.1" />
        </label>
        <label>
          <span>Частота модуляции <small>кГц</small></span>
          <input v-model.number="parameters.modulatingKHz" type="number" min="0.1" max="20" step="0.1" />
        </label>
        <label>
          <span>Амплитуда модуляции</span>
          <input v-model.number="parameters.modulationAmplitude" type="number" min="0" max="2" step="0.05" />
        </label>
        <label>
          <span>Мощность шума</span>
          <input v-model.number="parameters.noisePower" type="number" min="0" max="2" step="0.01" />
        </label>
        <label>
          <span>Количество отсчётов</span>
          <select v-model.number="parameters.sampleCount">
            <option v-for="count in sampleCounts" :key="count" :value="count">{{ count.toLocaleString('ru-RU') }}</option>
          </select>
        </label>
      </div>
      <div class="control-footer">
        <div class="buttons">
          <button class="start-button" :disabled="running" @click="start">▶ Старт</button>
          <button class="stop-button" :disabled="!running" @click="stop">■ Стоп</button>
        </div>
        <span>{{ running ? 'Расчет идет' : 'Остановлен' }}</span>
        <div class="metrics">
          <span>Циклов <strong>{{ cycles }}</strong></span>
          <span>Среднее <strong>{{ averageTime.toFixed(2) }} мс</strong></span>
          <span>Максимум <strong>{{ maxTime.toFixed(2) }} мс</strong></span>
        </div>
      </div>
      <div class="memory-card" aria-live="polite">
        <span>Память расчёта (массивы)</span>
        <strong>{{ data ? `≈ ${(data.memoryBytes / 1024 / 1024).toFixed(2)} МиБ` : '—' }}</strong>
      </div>
      <p v-if="error" class="error" role="alert">{{ error }}</p>
    </section>

    <section class="charts" aria-label="Графики сигнала">
      <article class="chart-card">
        <div class="chart-heading"><h2>Модулирующий сигнал</h2><span>ВРЕМЯ</span></div>
        <PlotCanvas :values="data?.modulating.values" :x-start="data?.modulating.xStart"
          :x-step="data?.modulating.xStep" :domain-end="data?.modulating.domainEnd"
          :y-min="-modulationRange" :y-max="modulationRange" unit="Время, мс" color="#0a8b81" />
      </article>
      <article class="chart-card">
        <div class="chart-heading"><h2>Несущая частота</h2><span>УВЕЛИЧЕННЫЙ УЧАСТОК</span></div>
        <PlotCanvas :values="data?.carrier.values" :x-start="data?.carrier.xStart"
          :x-step="data?.carrier.xStep" :domain-end="data?.carrier.domainEnd"
          :y-min="-1.2" :y-max="1.2" unit="Время, мкс" color="#7565c9" />
      </article>
      <article class="chart-card">
        <div class="chart-heading"><h2>АМ сигнал с шумом</h2><span>ОГИБАЮЩАЯ</span></div>
        <PlotCanvas :minimum="data?.result.minimum" :maximum="data?.result.maximum"
          :x-start="data?.result.xStart" :x-step="data?.result.xStep"
          :domain-end="data?.result.domainEnd" :y-min="-resultRange" :y-max="resultRange"
          unit="Время, мс" color="#147ca6" />
      </article>
      <article class="chart-card">
        <div class="chart-heading"><h2>Спектр возле несущей</h2><span>АМПЛИТУДА, дБ</span></div>
        <PlotCanvas :values="data?.spectrum.values" :x-start="data?.spectrum.xStart"
          :x-step="data?.spectrum.xStep" :domain-start="data?.spectrum.domainStart"
          :domain-end="data?.spectrum.domainEnd" :y-min="-100" :y-max="10"
          unit="Частота, кГц" color="#df8548" @view-change="setSpectrumView" />
      </article>
    </section>

    <footer>
      Шаг дискретизации 0,1 мкс · Длительность записи {{ durationSeconds.toLocaleString('ru-RU') }} с · Новый шум на каждом цикле
      <template v-if="data && parameters.sampleCount > data.spectrumSampleCount">
        · Спектр по окну {{ data.spectrumSampleCount.toLocaleString('ru-RU') }} отсчётов; временной график по выборкам
      </template>
      <template v-if="data && spectrumView.end - spectrumView.start < 1 && data.spectrumSampleCount === parameters.sampleCount">
        · Для более детального спектра увеличьте количество отсчётов
      </template>
    </footer>
  </main>
</template>
