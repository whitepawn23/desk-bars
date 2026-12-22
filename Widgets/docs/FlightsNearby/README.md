# Vuelos cercanos

Cuenta las aeronaves que la fuente detecta alrededor del aeropuerto seleccionado. El detalle enumera hasta cinco de las más cercanas. Cuando hay datos, muestra su identificación, distancia en kilómetros, altitud en pies y velocidad en nudos.

En la **Biblioteca de widgets**, abre el engranaje de **Vuelos cercanos**. Elige **Aeropuerto**, **Radio de búsqueda** en millas náuticas y **Actualizar cada**. La configuración inicial usa Bogotá–El Dorado, 25 millas náuticas y 5 minutos. Puedes consultar cada 5, 10 o 15 minutos.

La ficha usa posiciones ADS-B de adsb.lol y depende de la cobertura de los receptores. Si falla la consulta, puede conservar las últimas posiciones conocidas y retirar el indicador de datos en vivo. Sin datos disponibles para la selección, muestra `—`.

**Identificador** `flights-nearby` · [Código fuente](../../FlightsNearby.cs)
