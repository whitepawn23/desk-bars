# Calidad del aire

Muestra el índice estimado de calidad del aire de Estados Unidos (AQI) para la ciudad seleccionada. La ficha combina el índice con su categoría y resume la concentración de PM2.5. Al pasar el cursor puedes consultar PM2.5, PM10, la hora de la estimación y su zona horaria.

## Configuración

En la **Biblioteca de widgets**, abre el engranaje de **Calidad del aire**. Elige una **Ciudad** y un intervalo en **Actualizar cada**. La configuración inicial usa Bogotá y consulta cada 30 minutos. Puedes elegir 15 minutos, 30 minutos o 1 hora.

## Fuente y disponibilidad

La implementación consulta las estimaciones de Open-Meteo basadas en CAMS. Los datos provienen de un modelo. Si una consulta falla, la ficha conserva la última lectura de esa ciudad cuando está disponible y avisa en el detalle. Si no hay una lectura anterior, muestra `—`.

**Identificador** `air-quality` · [Código fuente](../../AirQuality.cs)
