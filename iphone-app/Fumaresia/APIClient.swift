import Foundation

enum APIError: LocalizedError {
    case badURL
    case http(Int, String)
    case decoding(String)

    var errorDescription: String? {
        switch self {
        case .badURL: return "Endereço inválido."
        case .http(let code, let message): return "HTTP \(code): \(message)"
        case .decoding(let message): return "Resposta inválida: \(message)"
        }
    }
}

struct APIClient: Sendable {
    let session: URLSession = URLSession(configuration: .default)

    private func url(_ path: String, query: [URLQueryItem]) throws -> URL {
        guard var components = URLComponents(url: AppConfig.baseURL, resolvingAgainstBaseURL: false) else {
            throw APIError.badURL
        }
        components.path = path.hasPrefix("/") ? path : "/" + path
        components.queryItems = query.isEmpty ? nil : query
        guard let url = components.url else { throw APIError.badURL }
        return url
    }

    private func request(_ path: String, method: String = "GET", query: [URLQueryItem] = [], body: Data? = nil) throws -> URLRequest {
        var request = URLRequest(url: try url(path, query: query))
        request.httpMethod = method
        request.setValue("Bearer \(AppConfig.deviceToken)", forHTTPHeaderField: "Authorization")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        if let body {
            request.httpBody = body
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        return request
    }

    private func decode<T: Decodable>(_ type: T.Type, data: Data, response: URLResponse) throws -> T {
        guard let http = response as? HTTPURLResponse else { throw APIError.http(0, "sem resposta") }
        guard (200..<300).contains(http.statusCode) else {
            let text = String(data: data, encoding: .utf8) ?? ""
            throw APIError.http(http.statusCode, String(text.prefix(300)))
        }
        do {
            return try JSONDecoder().decode(T.self, from: data)
        } catch {
            throw APIError.decoding(error.localizedDescription)
        }
    }

    func get<T: Decodable>(_ path: String, query: [URLQueryItem] = []) async throws -> T {
        let (data, response) = try await session.data(for: try request(path, query: query))
        return try decode(T.self, data: data, response: response)
    }

    func getOptional<T: Decodable>(_ path: String) async throws -> T? {
        let (data, response) = try await session.data(for: try request(path))
        guard let http = response as? HTTPURLResponse else { return nil }
        if http.statusCode == 204 { return nil }
        guard (200..<300).contains(http.statusCode) else {
            let text = String(data: data, encoding: .utf8) ?? ""
            throw APIError.http(http.statusCode, String(text.prefix(300)))
        }
        if data.isEmpty { return nil }
        return try JSONDecoder().decode(T.self, from: data)
    }

    func post<T: Decodable, Body: Encodable>(_ path: String, body: Body) async throws -> T {
        let data = try JSONEncoder().encode(body)
        let (responseData, response) = try await session.data(for: try request(path, method: "POST", body: data))
        return try decode(T.self, data: responseData, response: response)
    }

    func postEmpty<Body: Encodable>(_ path: String, body: Body) async throws {
        let data = try JSONEncoder().encode(body)
        let (responseData, response) = try await session.data(for: try request(path, method: "POST", body: data))
        guard let http = response as? HTTPURLResponse, (200..<300).contains(http.statusCode) else {
            let text = String(data: responseData, encoding: .utf8) ?? ""
            throw APIError.http((response as? HTTPURLResponse)?.statusCode ?? 0, String(text.prefix(300)))
        }
    }

    func postWithoutBody(_ path: String) async throws {
        let (responseData, response) = try await session.data(for: try request(path, method: "POST"))
        guard let http = response as? HTTPURLResponse, (200..<300).contains(http.statusCode) else {
            let text = String(data: responseData, encoding: .utf8) ?? ""
            throw APIError.http((response as? HTTPURLResponse)?.statusCode ?? 0, String(text.prefix(300)))
        }
    }
}

struct CommandResponse: Codable, Sendable {
    let topic: String?
    let value: String?
}
