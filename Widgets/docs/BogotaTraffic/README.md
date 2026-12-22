# Tráfico en Bogotá

La ficha muestra en minutos la mayor demora entre los reportes recientes que coinciden con los filtros del widget. El detalle separa las demoras, los cierres reportados, los cierres programados por obras y los desvíos programados para el día. La hora de actualización corresponde a Bogotá.

## Configuración

En la **Biblioteca de widgets**, abre el engranaje de **Tráfico en Bogotá** y cambia **Actualizar cada**. El intervalo inicial es de 5 minutos.

## Fuente y disponibilidad

Consulta reportes de Waze y capas de obras y desvíos del SIMUR de Bogotá. Cada consulta se trata por separado. El detalle distingue entre una fuente indisponible y una consulta sin registros que coincidan. Si no encuentra una demora que pueda mostrar en la ficha, el valor principal queda en `—`.

**Identificador** `bogota-traffic` · [Código fuente](../../BogotaTraffic.cs)
