import sqlite3
from pathlib import Path

database_path = Path(__file__).parent / "new_sensor_data.db"

READER_STATES = {
    "reader_grupperum": ("grupperum", "ude"),
    "reader_toilet": ("toilet", "grupperum"),
}


def load_epc_data():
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


def locate(epc_id, readers):
    reader, (read_count, last_seen) = max(
        readers.items(),
        key=lambda item: item[1][1]
    )

    states = READER_STATES.get(reader.casefold())
    if states is None:
        return reader.split("_", 1)[1], last_seen

    state_index = (read_count - 1) % len(states)
    return states[state_index], last_seen

