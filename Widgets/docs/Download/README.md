# Descarga

Mide la tasa de datos que reciben los adaptadores de red activos de Windows. La unidad cambia según la tasa entre B/s, KiB/s y MiB/s. El detalle ofrece el promedio y el pico de las últimas mediciones, y la ficha mantiene una serie de hasta 30 muestras.

En la **Biblioteca de widgets**, abre el engranaje de **Descarga** y ajusta **Actualizar cada**. El intervalo inicial es de 1 segundo y admite de 1 a 60 segundos.

La primera muestra establece la referencia. También se necesita una referencia nueva cuando cambia el conjunto de adaptadores. Durante esa espera, el detalle indica que todavía falta una medición. El muestreo excluye las interfaces de bucle local y los túneles.

**Identificador** `download` · [Código fuente](../../Download.cs)
