import SwiftUI

struct Card<Content: View>: View {
    @ViewBuilder let content: () -> Content

    var body: some View {
        VStack(alignment: .leading, spacing: 8, content: content)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding()
            .background(Color(.secondarySystemBackground))
            .clipShape(RoundedRectangle(cornerRadius: 14))
    }
}

struct TitleValue: View {
    let title: String
    let value: String

    var body: some View {
        HStack {
            Text(title)
                .foregroundStyle(.secondary)
            Spacer()
            Text(value)
                .fontWeight(.semibold)
                .multilineTextAlignment(.trailing)
        }
        .font(.subheadline)
    }
}

struct SectionTitle: View {
    let title: String

    var body: some View {
        Text(title)
            .font(.headline)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.top, 4)
    }
}

enum Formatting {
    static func value(_ value: Double?, digits: Int = 0, suffix: String = "") -> String {
        guard let value else { return "sem dados" }
        return String(format: "%.\(digits)f%@", value, suffix)
    }

    static func date(_ value: String?) -> String {
        guard let date = DateParsing.parse(value) else { return "sem dados" }
        return date.formatted(date: .abbreviated, time: .shortened)
    }
}
