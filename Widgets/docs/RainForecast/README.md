# Clima

Muestra la temperatura actual y, cuando está disponible, la probabilidad de precipitación del intervalo correspondiente. El detalle incluye las condiciones, la sensación térmica, la humedad, el viento y la probabilidad de precipitación en las próximas horas cuando la fuente entrega esos datos.

En la **Biblioteca de widgets**, abre el engranaje de **Clima** y configura **Ciudad** y **Actualizar cada**. La configuración inicial usa Bogotá y consulta cada 15 minutos. Puedes elegir 5, 15 o 30 minutos, o 1 hora.

La implementación consulta Open-Meteo y presenta las horas en la zona de la ciudad. Si la consulta falla, puede mostrar una actualización reciente guardada para esa ciudad, con un aviso en el detalle. Si el pronóstico no está disponible, la ficha muestra `—`.

**Identificador** `rain-forecast` · [Código fuente](../../RainForecast.cs)
