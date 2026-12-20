import sqlite3
from pathlib import Path

database_path = Path(__file__).parent / "sensor_data.db"


def load_epc_data():
    """
    Denne funktion henter dataen fra databasen og tilføjer den data til en ordbog.
    Den opretter en forbindelse til databasen "new_sensor_data.db" og laver en SQL-prompt, der henter epc, reader, hvor mange gange den er blevet læst, og hvornår den sidst blev set.

    Returnerer:
    Funktionen returnerer en ordbog der indeholder epc-ID, reader, hvor mange gange epc'et er læst, og hvornår den sidst blev læst.

    """
    with sqlite3.connect(
        f"file:{database_path}?mode=ro",
        uri=True
    ) as connection:
        cursor = connection.cursor()

        cursor.execute("""
            SELECT epc, reader, COUNT(*), MIN(timestamp), MAX(timestamp)
            FROM measurements
            GROUP BY epc, reader
        """)

        matches = cursor.fetchall()

    epc_data = {}

    for epc, reader, read_count, first_seen, last_seen in matches:
        epc_data.setdefault(epc, {})[reader] = (
            read_count,
            first_seen,
            last_seen
        )

    return epc_data

def reset():
    """
    Denne funktion sletter alle målinger i databasen i tabellen measurements.
    """
    with sqlite3.connect(database_path) as connection:
        cursor = connection.cursor()
        cursor.execute("DELETE FROM measurements")

def locate(epc_data):
    """
    Funktionen bestemmer placeringen hvor alle tags befinder sig, der er defineret i epc_data. 
    For hver epc bliver lavet en liste, hvor dets epc, sidste reader der læste og dets antal læsninger, og hvornår, samt hvornår første læsning blev lavet.
    Første læsning bruges til at sortere listen, så hver EPC får et unikt ID, der ikke kan ændres.
    Logikken bruger READER_STATES til at vide hvilke to rum en reader er placeret imellem.
    
    Parameter:
    epc_data: En ordbog, der indeholder readers og deres tilhørende read_count og last_seen.

    Returnerer:
    Funktionen returnerer en liste med data for hvert EPC og et unikt ID.
    """

    READER_STATES = {
        #'<readerens navn>': (1.rum, 2.rum),
        "reader_grupperum": ("ude", "grupperum"),
        "reader_toilet": ("grupperum", "toilet"),
    }
    tag_locations = []
    for (epc, readers) in epc_data.items():
        reader, (read_count, _, last_seen) = max(
            readers.items(),
            key=lambda item: item[1][2]
        )
        first_seen = min(data[1] for data in readers.values())

        states = READER_STATES[reader.casefold()]
        state_index = read_count % 2
        room = states[state_index]
        tag_locations.append([epc, room, first_seen, last_seen])



    #Sorteres ud fra første sete tidspunkt og giver et unikt ID.
    tag_locations.sort(key=lambda item: item[2])
    for id_number,tag in enumerate(tag_locations, start=1):
        tag.insert(0, id_number)

    return tag_locations
