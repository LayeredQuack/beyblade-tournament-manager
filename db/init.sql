CREATE TABLE IF NOT EXISTS players (
    id INT AUTO_INCREMENT PRIMARY KEY,
    username VARCHAR(64) NOT NULL UNIQUE,
    display_name VARCHAR(100) NOT NULL,
    contact_info TEXT NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP
);

CREATE TABLE IF NOT EXISTS tournaments (
    id INT AUTO_INCREMENT PRIMARY KEY,
    name VARCHAR(150) NOT NULL,
    status VARCHAR(32) NOT NULL DEFAULT 'Swiss',
    swiss_rounds_total INT NOT NULL DEFAULT 4,
    current_round INT NOT NULL DEFAULT 1,
    top_cut_size INT NOT NULL DEFAULT 8,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    completed_at DATETIME NULL
);

CREATE TABLE IF NOT EXISTS tournament_entries (
    id INT AUTO_INCREMENT PRIMARY KEY,
    tournament_id INT NOT NULL,
    player_id INT NOT NULL,
    seed INT NOT NULL DEFAULT 0,
    wins INT NOT NULL DEFAULT 0,
    losses INT NOT NULL DEFAULT 0,
    byes INT NOT NULL DEFAULT 0,
    points_given INT NOT NULL DEFAULT 0,
    points_received INT NOT NULL DEFAULT 0,
    is_eliminated TINYINT(1) NOT NULL DEFAULT 0,
    UNIQUE KEY uq_tournament_player (tournament_id, player_id),
    CONSTRAINT fk_entry_tournament FOREIGN KEY (tournament_id) REFERENCES tournaments(id) ON DELETE CASCADE,
    CONSTRAINT fk_entry_player FOREIGN KEY (player_id) REFERENCES players(id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS matches (
    id INT AUTO_INCREMENT PRIMARY KEY,
    tournament_id INT NOT NULL,
    stage VARCHAR(32) NOT NULL DEFAULT 'Swiss',
    round_number INT NOT NULL,
    bracket_slot INT NOT NULL,
    player1_entry_id INT NOT NULL,
    player2_entry_id INT NULL,
    winner_entry_id INT NULL,
    player1_points INT NOT NULL DEFAULT 0,
    player2_points INT NOT NULL DEFAULT 0,
    player1_beyblades TEXT NOT NULL DEFAULT '',
    player2_beyblades TEXT NOT NULL DEFAULT '',
    is_completed TINYINT(1) NOT NULL DEFAULT 0,
    completed_at DATETIME NULL,
    CONSTRAINT fk_match_tournament FOREIGN KEY (tournament_id) REFERENCES tournaments(id) ON DELETE CASCADE,
    CONSTRAINT fk_match_p1 FOREIGN KEY (player1_entry_id) REFERENCES tournament_entries(id),
    CONSTRAINT fk_match_p2 FOREIGN KEY (player2_entry_id) REFERENCES tournament_entries(id),
    CONSTRAINT fk_match_winner FOREIGN KEY (winner_entry_id) REFERENCES tournament_entries(id)
);