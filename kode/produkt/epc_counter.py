import sqlite3
from pathlib import Path

database_path = Path(__file__).parent / "new_sensor_data.db"

READER_STATES = {
    "reader_grupperum": ("grupperum", "ude"),
    "reader_toilet": ("toilet", "grupperum"),
}


def load_epc_data():
    """
    Denne funktion henter dataen fra databasen og tilføjer den data til en ordbog.
    Den opretter en forbindelse til databasen "new_sensor_data.db" og laver en SQL-prompt, der henter epc, reader, hvor mange gange den er blevet læst, og hvornår den sidst blev set.

    """
    with sqlite3.connect(
        f"file:{database_path}?mode=ro",
        uri=True
    ) as connection:
        cursor = connection.cursor()

        cursor.execute("""
            SELECT epc, reader, COUNT(*), MAX(timestamp)
            FROM measurements
            WHERE epc IS NOT NULL
              AND reader IS NOT NULL
            GROUP BY epc, reader
            ORDER BY epc, reader
        """)

        matches = cursor.fetchall()

    epc_data = {}

    for epc, reader, read_count, last_seen in matches:
        epc_data.setdefault(epc, {})[reader] = (
            read_count,
            last_seen
        )

    return epc_data

def reset(Reset):
    """
    Denne funktion sletter alle målinger i databasen, hvis Reset er True.
    Den sættes til True ved at trykke på knappen "Reset målinger" i GUI_map.py.
    """
    if Reset:
        with sqlite3.connect(database_path) as connection:
            cursor = connection.cursor()
            cursor.execute("DELETE FROM measurements")


from datetime import datetime, timedelta

def locate(epc_id, readers):
    """
    Denne funktion bestemmer hvor tagget der læses befinder sig, og hvornår den sidst blev læst.
    Her bruges max til at definerer det seneste tidspunkt et tag er blevet læst, og hvilken reader der læste den.
    Her tager den states fra READER_STATES, som er en ordbog, der definerer de to værelser et ID kan være i baseret, på hvilken reader der læser dem.
    De states bliver brugt i state index, som bestemmer hvilket rum tagget befinder sig i, baseret på read count.
    """
    reader, (read_count, last_seen) = max(
        readers.items(),
        key=lambda item: item[1][1]
    )

    states = READER_STATES.get(reader.casefold())
    if states is None:
        return reader.split("_", 1)[1], last_seen

    state_index = (read_count - 1) % 2
    return states[state_index], last_seen

